"""Command cases shared by test_compat and fixtures/make_legacy_expected.py (legacy stato.py vs the rz wrapper)."""
import os
import subprocess
import sys

READ_ONLY = [
    ["list", "--json"],
    ["list", "--attive", "--json"],
    ["list"],
    ["list", "--attive"],
    ["get", "B-2"],
    ["get", "nope"],
    ["can-launch"],
    ["cloud-status", "--json"],
    ["cloud-status"],
]

SEQUENCE = [
    ["add", "NEW1", "--branch", "task/NEW1"],
    ["add", "NEW1"],
    ["add", "bad id"],
    ["advance", "NEW1", "--to", "gate", "--dry-run"],
    ["set-max", "2"],
    ["move", "NEW1", "lanciata", "--pid", "777", "--pid-inizio", "1792400000.25"],
    ["advance", "NEW1", "--to", "in_review", "--note", "review please"],
    ["move", "NEW1", "unita"],
    ["move", "NEW1", "gate", "--gate-log", "gate.log"],
    ["move", "NEW1", "bogus"],
    ["cost-add", "--cloud-usd", "1.5"],
    ["cost-add", "--cloud-usd", "-3"],
    ["list", "--json"],
    ["cloud-status", "--json"],
]

# fields that carry wall-clock time: compared for presence, not value
VOLATILE = ("aggiornato", "avvio")


def env_for(data_dir):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("RYZHUK_", "RZ_"))}
    env.update(RYZHUK_STATO_DIR=data_dir, RYZHUK_LETTORE_OFF="1", RYZHUK_POSTINO_DRY="1")
    return env


def run_sequence(script, data_dir, cases):
    out = []
    for argv in cases:
        r = subprocess.run([sys.executable, "-I", script] + argv, capture_output=True, text=True,
                           encoding="utf-8", errors="replace", env=env_for(data_dir), timeout=60,
                           stdin=subprocess.DEVNULL)
        out.append({"argv": argv, "rc": r.returncode, "stdout": r.stdout, "stderr": r.stderr})
    return out


def scrub(task):
    return {k: ("<time>" if (k in VOLATILE and v) else v) for k, v in task.items()}
