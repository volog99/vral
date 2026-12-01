#!/usr/bin/env python3
"""Compose a process-v2 brief from a hand-written task body (no AI), then lint it.

Why (BATCH1127, 2026-11-27): in the cloud the coordinator wrote six briefs by hand; heredocs that mention git are
blocked by the repo hook, so the body is written with the Write tool and this script adds the fixed head.
Why not in the bot: it runs once per brief inside a coordinator turn, not on a schedule (same role as make-brief.ps1,
which needs a template; this one takes a free body for tasks that are not in an approved plan).

Usage: python3 -I scripts/brief-from-body.py <body.md> <out.md>
  body placeholders: {{R}} -> repo root, {{ERRORI}} -> the output of scripts/brief-context.py for the body itself (its
  `Rule files:` and path-like tokens): at most 15 lessons + recurring-finding lines of the brief's area, or `nessuna`.
Output: the fixed head docs/process/briefs/TESTA.txt (byte-identical, prompt cache) + the body; then
  scripts/lint-brief.ps1 -Path <out> runs and its verdict is printed. Exit: 0 BRIEF OK, 1 lint failed, 2 usage error.
"""
import importlib.util
import pathlib
import shutil
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parent.parent
_spec = importlib.util.spec_from_file_location("brief_context", REPO / "scripts" / "brief-context.py")
ctx = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(ctx)


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print(__doc__.strip().splitlines()[0], file=sys.stderr)
        print("usage: python3 -I scripts/brief-from-body.py <body.md> <out.md>", file=sys.stderr)
        return 2
    body_path, out_path = pathlib.Path(argv[1]), pathlib.Path(argv[2])
    if not body_path.is_file():
        print(f"brief-from-body: body not found: {body_path}", file=sys.stderr)
        return 2
    body = body_path.read_text(encoding="utf-8")
    rules, files = ctx.parse_body(body)
    lessons, findings = ctx.select(rules, files)
    body = body.replace("{{ERRORI}}", ctx.render(lessons, findings)).replace("{{R}}", str(REPO))
    head = (REPO / "docs/process/briefs/TESTA.txt").read_text(encoding="utf-8")
    out_path.write_text(head + body, encoding="utf-8")
    shell = shutil.which("powershell") or shutil.which("pwsh")
    if not shell:
        print("brief-from-body: powershell not found, brief written but not linted", file=sys.stderr)
        return 1
    run = subprocess.run([shell, "-NoProfile", "-File", str(REPO / "scripts/lint-brief.ps1"), "-Path", str(out_path)],
                         capture_output=True, text=True)
    print((run.stdout + run.stderr).strip())
    return 0 if run.returncode == 0 else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
