"""Regenerate legacy_expected.json by running the ORIGINAL (pre-rz) stato.py on a temp copy of legacy_STATO.json.

Usage: python -I make_legacy_expected.py <path-to-original-stato.py>
Only a temp directory is touched; the real STATO.json is never read or written.
"""
import json
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))  # tests dir, for compat_cases

from compat_cases import READ_ONLY, SEQUENCE, run_sequence  # noqa: E402


def main(argv):
    if len(argv) != 2 or not os.path.isfile(argv[1]):
        print("usage: make_legacy_expected.py <original stato.py>", file=sys.stderr)
        return 2
    src = os.path.abspath(argv[1])
    out = {}
    with tempfile.TemporaryDirectory(prefix="rz-legacy-") as d:
        shutil.copy(os.path.join(HERE, "legacy_STATO.json"), os.path.join(d, "STATO.json"))
        out["read_only"] = run_sequence(src, d, READ_ONLY)
    with tempfile.TemporaryDirectory(prefix="rz-legacy-") as d:
        shutil.copy(os.path.join(HERE, "legacy_STATO.json"), os.path.join(d, "STATO.json"))
        out["sequence"] = run_sequence(src, d, SEQUENCE)
        with open(os.path.join(d, "STATO.json"), encoding="utf-8") as f:
            out["final_task"] = json.load(f)["task"]["NEW1"]
    with open(os.path.join(HERE, "legacy_expected.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
        f.write("\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
