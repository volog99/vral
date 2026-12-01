#!/usr/bin/env python3
"""Pick at most N lessons + recurring-finding lines that match the area of one brief (deterministic, no AI).

Why (PROC1127B, study 2026-11-27 item 4): every brief got the last 8 lessons whatever the area and no finding line, or the
whole 150-line checklist. This keeps the lines an implementer can actually tick.
Why not in the bot: it runs once per brief inside a coordinator turn (called by brief-from-body.py and plan-brief.sh).

Usage: python3 -I scripts/brief-context.py [--body FILE] [--rules a,b] [--files p1 p2 ...] [--paths-in FILE:START-END]
         [--findings F] [--lessons F] [--security-paths F] [--max 15]
  --body reads names after `Rule files:` / `Rule files to read:` and path-like tokens; --paths-in reads path-like tokens
  from a line range (a plan section). Defaults: docs/process/RECURRING-FINDINGS.md, LEZIONI.md, SECURITY-PATHS.txt.
Selection: (1) every `- [ ]` item of `## Always`; (2) up to 4 lessons whose area (2nd `|` field) is an alias of an area,
  newest (bottom) first; (3) fill to --max with other finding items, first those of a relevant section (Security-relevant slices if
  security, Tests if tests, Gates and scripts if script), then those matching an area keyword, newest first. No area: Always + the
  newest 4 lessons. Output: lessons, the Checklist label, findings; `nessuna` when both are empty. Exit 0, 2 usage error.
"""
import argparse
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parent.parent
LABEL = "Checklist (docs/process/RECURRING-FINDINGS.md; in the report tick each line ok + test name or n/a):"
MAX_LESSONS = 4
# area -> (lesson area aliases, finding keywords); matched case-insensitively as whole words.
KEYWORDS = {
    "security": (("security", "sicurezza"), ("audit", "token", "secret", "capability", "approval", "policy", "redact")),
    "endpoint": (("endpoint", "backend"), ("endpoint", "HTTP", "500", "route")),
    "sqlite-store": (("sqlite", "backend"), ("SQLite", "migration", "transaction")),
    "tests": (("test", "tests"), ("test", "assert", "flaky", "mutation")),
    "panel": (("pannello", "panel"), ("panel", "JS", "DOM", "fetch")),
    "script": (("script", "gate", "process"), ("script", "PowerShell", "hook", "exit code", "gate")),
    "python": (("script",), ("python", "stdlib")),
    "csharp": (("backend", "csharp"), ("C#", "analyzer")),
    "docs": (("doc", "docs"), ("docs", "documentation")),
}
RULE_AREA = {"security": "security", "endpoint": "endpoint", "sqlite-store": "sqlite-store", "tests": "tests",
             "panel-js": "panel", "powershell-script": "script", "python-rz": "python", "csharp": "csharp", "docs": "docs"}
SECTION_AREA = {"security-relevant slices": "security", "tests": "tests", "gates and scripts": "script"}
ROOT_SEGMENTS = ("src", "tests", "scripts", ".claude", "docs", "android")
PATH_RX = re.compile(r"(?<![\w.-])((?:[\w.-]+/)+[\w.-]+|[\w-]+\.(?:cs|ps1|sh|py|md|json|js|txt|html|kt|csproj|props|toml))(?![\w-])")


def parse_body(text):
    """Return (rule names, path-like tokens) found in a brief body, in order, no duplicates."""
    rules = []
    for m in re.finditer(r"(?im)\brule files(?:\s+to\s+read)?\s*:\s*([^\r\n]*)", text):
        v = re.sub(r"\{\{[^}]*\}\}|\([^)]*\)", "", m.group(1))
        v = re.split(r"(?:\.\s|\.$|;|\|)", v)[0]
        for tok in re.split(r"\s*(?:,|\+|\band\b)\s*", v):
            n = re.sub(r"\.md$", "", tok.strip().strip("`"))
            if re.fullmatch(r"[A-Za-z0-9_-]+", n) and n not in rules:
                rules.append(n)
    return rules, paths_of(text)


def paths_of(text):
    out = []
    for m in PATH_RX.finditer(text.replace("{{R}}/", "").replace("\\", "/")):
        p = norm_path(m.group(1))
        if p not in out:
            out.append(p)
    return out


def norm_path(p):
    p = p.replace("\\", "/")
    p = re.sub(r"^.*?\.claude/worktrees/[^/]+/", "", p)
    root = str(REPO).replace("\\", "/") + "/"
    if p.startswith(root):
        p = p[len(root):]
    parts = p.split("/")
    # An absolute path (POSIX or Windows drive) keeps only its repo-relative tail: from the first repo root segment.
    if parts[0] not in ROOT_SEGMENTS:
        for i, seg in enumerate(parts[:-1]):
            if seg in ROOT_SEGMENTS:
                return "/".join(parts[i:])
    return p


def read_lines(path):
    return pathlib.Path(path).read_text(encoding="utf-8-sig").splitlines()


def parse_security(path):
    keys = {"security-dirs": [], "security-files": [], "security-prefixes": []}
    for line in read_lines(path):
        k, _, v = line.partition(":")
        if k.strip() in keys and not line.startswith("#"):
            keys[k.strip()] = [t for t in re.split(r"[\s,|]+", v) if t]
    return keys


def is_security(path, sec):
    parts = path.split("/")
    if any(path.startswith(p) for p in sec["security-prefixes"]):
        return True
    if parts[-1] in sec["security-files"]:
        return True
    if parts[0] in ("src", "tests") or "src" in parts or "tests" in parts:
        return any(seg in sec["security-dirs"] for seg in parts[:-1]) or any(parts[-1].startswith(d) for d in sec["security-dirs"])
    return False


def areas_of(rules, files, sec):
    areas = []

    def add(a):
        if a and a not in areas:
            areas.append(a)
    for r in rules:
        add(RULE_AREA.get(r))
    for f in files:
        name = f.rsplit("/", 1)[-1]
        if is_security(f, sec):
            add("security")
        elif f.endswith(".md") or f.startswith("docs/"):
            add("docs")
        if f.startswith("src/") and f.endswith(".cs"):
            add("csharp")
        if f.startswith("tests/"):
            add("tests")
        if name.endswith("Panel.cs"):
            add("panel")
        if (f.startswith("scripts/") and name.endswith((".ps1", ".sh"))) or f.startswith(".claude/hooks"):
            add("script")
        if name.endswith(".py"):
            add("python")
    return areas


def kw_match(text, kw):
    return re.search(r"(?<!\w)" + re.escape(kw) + r"(?!\w)", text, re.I) is not None


def select(rules, files, findings_path=None, lessons_path=None, security_path=None, max_lines=15):
    """Return (lesson lines, finding lines); together never more than max_lines."""
    findings_path = findings_path or REPO / "docs/process/RECURRING-FINDINGS.md"
    lessons_path = lessons_path or REPO / "docs/process/LEZIONI.md"
    security_path = security_path or REPO / "docs/process/SECURITY-PATHS.txt"
    areas = areas_of(rules, [norm_path(f) for f in files], parse_security(security_path))
    aliases = {a.lower() for ar in areas for a in KEYWORDS[ar][0]}
    kws = [k for ar in areas for k in KEYWORDS[ar][1]]
    always, others, section = [], [], ""
    for line in read_lines(findings_path):
        if line.startswith("## "):
            section = line[3:].strip().lower()
        elif line.startswith("- [ ]"):
            if section == "always":
                always.append(line)
            else:
                others.append((section, line))
    always = always[:max_lines]
    lessons = [l for l in read_lines(lessons_path) if l.startswith("- ")]
    if areas:
        lessons = [l for l in lessons if len(l.split("|")) > 1 and l.split("|")[1].strip().lower() in aliases]
    lessons = lessons[::-1][:min(MAX_LESSONS, max_lines - len(always))]
    room = max_lines - len(always) - len(lessons)
    fill = []
    # Two passes: items of a section that matches the area first, then keyword matches ("test" alone is broad); newest first.
    for by_section in (True, False):
        for sec, line in reversed(others):
            if len(fill) >= room:
                break
            hit = SECTION_AREA.get(sec.split(" (")[0]) in areas if by_section else any(kw_match(line, k) for k in kws)
            if hit and line not in fill:
                fill.append(line)
    return lessons, always + fill


def render(lessons, findings):
    if not lessons and not findings:
        return "nessuna"
    return "\n".join(lessons + [LABEL] + findings)


def main(argv):
    ap = argparse.ArgumentParser(description="select lessons and recurring findings for a brief")
    ap.add_argument("--body")
    ap.add_argument("--rules", default="")
    ap.add_argument("--files", nargs="*", default=[])
    ap.add_argument("--paths-in")
    ap.add_argument("--findings")
    ap.add_argument("--lessons")
    ap.add_argument("--security-paths")
    ap.add_argument("--max", type=int, default=15)
    a = ap.parse_args(argv)
    rules = [r.strip().strip("`") for r in a.rules.split(",") if r.strip()]
    files = [norm_path(f) for f in a.files]
    try:
        if a.body:
            r, f = parse_body(pathlib.Path(a.body).read_text(encoding="utf-8-sig"))
            rules += [x for x in r if x not in rules]
            files += f
        if a.paths_in:
            name, _, rng = a.paths_in.rpartition(":")
            s, _, e = rng.partition("-")
            files += paths_of("\n".join(read_lines(name)[int(s) - 1:int(e or s)]))
        lessons, found = select(rules, files, a.findings, a.lessons, a.security_paths, a.max)
    except (OSError, ValueError) as ex:
        print(f"brief-context: {ex}", file=sys.stderr)
        return 2
    sys.stdout.buffer.write((render(lessons, found) + "\n").encode("utf-8"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
