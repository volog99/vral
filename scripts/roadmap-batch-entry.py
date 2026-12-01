#!/usr/bin/env python3
"""Add or update one task row of a batch phase in docs/ROADMAP.json (no AI, no manual JSON editing).

Why (BATCH1127, 2026-11-27): the coordinator records every integrated task in the owner's roadmap; editing the
80 KB JSON by hand is error-prone and the same steps repeat for every task.
Why not in the bot: it runs once per integration inside a coordinator turn (same role as docs-sync.ps1, which only
changes a status); rz has no roadmap-writing module.

The batch phase must be the LAST phase of the file: the script rewrites only that phase's text block (one task per
line, like the newer phases) and leaves every byte before it untouched, so the diff stays small.

Usage:
  python3 -I scripts/roadmap-batch-entry.py --phase fase-13 --phase-title "Fase 13 · ..." [--phase-note "..."] \
      --id ID --title "..." --status done|in_progress|todo|blocked --summary "..." [--result "..."] \
      [--work "ruolo=cosa"]... [--issue "titolo=testo"]...
Exit: 0 written, 2 usage error (bad status, empty text, id present in another phase, phase not last).
"""
import argparse
import datetime
import json
import pathlib
import re
import sys

ROADMAP = pathlib.Path(__file__).resolve().parent.parent / "docs" / "ROADMAP.json"
STATUSES = {"done", "in_progress", "todo", "blocked"}
TAIL = "\n  ]\n}"
MAX_TASKS_PER_PHASE = 50  # keep equal to RoadmapReader.MaxTasksPerPhase


def render_phase(phase: dict) -> str:
    head = {k: v for k, v in phase.items() if k != "tasks"}
    lines = ["    {"]
    lines += [f"      {json.dumps(k, ensure_ascii=False)}: {json.dumps(v, ensure_ascii=False)}," for k, v in head.items()]
    lines.append('      "tasks": [')
    tasks = [f"        {json.dumps(t, ensure_ascii=False)}" for t in phase.get("tasks", [])]
    lines.append(",\n".join(tasks))
    lines += ["      ]", "    }"]
    return "\n".join(l for l in lines if l != "")


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    for name in ("--phase", "--id", "--title", "--status", "--summary"):
        ap.add_argument(name, required=True)
    for name in ("--phase-title", "--phase-note", "--result"):
        ap.add_argument(name)
    ap.add_argument("--work", action="append", default=[])
    ap.add_argument("--issue", action="append", default=[])
    a = ap.parse_args(argv[1:])
    if a.status not in STATUSES or not a.title.strip() or not a.summary.strip():
        print("roadmap-batch-entry: bad status or empty title/summary", file=sys.stderr)
        return 2
    text = ROADMAP.read_text(encoding="utf-8")
    data = json.loads(text)
    phases = data["phases"]
    for ph in phases:
        if ph["id"] != a.phase and any(t.get("id") == a.id for t in ph.get("tasks", [])):
            print(f"roadmap-batch-entry: {a.id} already lives in {ph['id']}", file=sys.stderr)
            return 2
    stripped = text.rstrip()
    if not stripped.endswith(TAIL.strip("\n")) or not stripped.endswith("]\n}"):
        print("roadmap-batch-entry: unexpected file tail", file=sys.stderr)
        return 2
    body_end = stripped.rfind("\n  ]")
    if phases[-1]["id"] == a.phase:
        phase = phases[-1]
        marker = '\n    {\n      "id": ' + json.dumps(a.phase, ensure_ascii=False)
        start = stripped.rfind(marker)
        if start < 0:
            print("roadmap-batch-entry: cannot locate the phase block", file=sys.stderr)
            return 2
        prefix = stripped[:start]
    elif any(p["id"] == a.phase for p in phases):
        print(f"roadmap-batch-entry: {a.phase} exists but is not the last phase", file=sys.stderr)
        return 2
    else:
        if not a.phase_title:
            print("roadmap-batch-entry: new phase needs --phase-title", file=sys.stderr)
            return 2
        phase = {"id": a.phase, "title": a.phase_title, "status": "in_progress"}
        if a.phase_note:
            phase["note"] = a.phase_note
        phase["tasks"] = []
        prefix = stripped[:body_end] + ","
    task = {"id": a.id, "title": a.title, "status": a.status, "summary": a.summary}
    work = [{"role": w.split("=", 1)[0].strip(), "what": w.split("=", 1)[1].strip()} for w in a.work if "=" in w]
    task["work"] = work
    # RoadmapReader wants issues as {title, text} objects (RepositoryRoadmapFileTests: zero warnings).
    task["issues"] = [{"title": i.split("=", 1)[0].strip(), "text": i.split("=", 1)[1].strip()} if "=" in i
                      else {"title": "Imprevisto", "text": i.strip()} for i in a.issue]
    if a.result:
        task["result"] = a.result
    tasks = phase.setdefault("tasks", [])
    for t in tasks:  # normalise rows written by the first version of this script (plain-string issues)
        t["issues"] = [x if isinstance(x, dict) else {"title": "Imprevisto", "text": str(x)} for x in t.get("issues", [])]
    idx = next((i for i, t in enumerate(tasks) if t.get("id") == a.id), None)
    if idx is None:
        if len(tasks) >= MAX_TASKS_PER_PHASE:  # RoadmapReader.MaxTasksPerPhase: more rows are cut with a 'truncated' warning
            print(f"roadmap-batch-entry: {a.phase} already has {len(tasks)} tasks (reader cap {MAX_TASKS_PER_PHASE}); "
                  "start a new phase with --phase <next id> --phase-title ...", file=sys.stderr)
            return 2
        tasks.append(task)
    else:
        tasks[idx] = task
    out = prefix + "\n" + render_phase(phase) + TAIL + "\n"
    stamp = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat()
    out = re.sub(r'("updated_at": )"[^"]*"', lambda m: m.group(1) + json.dumps(stamp), out, count=1)
    json.loads(out)  # never write an unparsable roadmap
    ROADMAP.write_text(out, encoding="utf-8")
    print(f"ROADMAP {a.phase} {a.id} {a.status}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
