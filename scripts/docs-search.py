#!/usr/bin/env python
"""docs-search: offline SQLite FTS5 full-text search over Ryzhuk Assistant documents.

Usage (stdlib only):
  python -I scripts/docs-search.py build [--repo DIR] [--extra-root [AREA:]PATH ...] [--db FILE]
  python -I scripts/docs-search.py query "terms" [--area docs|sessions|memory|all] [--limit 10] [--context 1]

Safety: the index lives outside git and outside the real assistant data dir; secret-looking
files are never indexed; every printed snippet is redacted; user terms are quoted and bound
as an FTS parameter.
"""
import argparse
import fnmatch
import hashlib
import os
import re
import sqlite3
import sys
import time

DEFAULT_DB = r"C:\Users\volob\.claude\tools\sessions\docs-index\docs.sqlite"
DEFAULT_EXTRA = [
    r"sessions:C:\Users\volob\.claude\tools\sessions",
    r"memory:C:\Users\volob\.claude\projects\C--Users-volob-Desktop-Ryzhuk-Assistant\memory",
]
AREAS = ("docs", "sessions", "memory", "all")
WINDOW = 40
OUTPUT_CAP = 3500
SNIPPET_MAX = 160
MAX_FILE_BYTES = 1_500_000
DOC_SUFFIXES = {".md", ".txt", ".json", ".hashes"}
SKIP_DIRS = {".git", "bin", "obj", "testresults", "node_modules", "ryzhukai.net", "ryzhuk os",
             "worktrees", "__pycache__"}
SKIP_NAME = re.compile(r"token|secret|credential|\.env", re.I)
SKIP_EXT = {".log", ".lock"}
SCHEMA_VERSION = "1"

# ---- redaction -------------------------------------------------------------------------
REDACTIONS = [
    re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|$)"),
    re.compile(r"\bgithub_pat_\w+"),
    re.compile(r"\bgh[pousr]_\w*"),
    re.compile(r"\bsk-[A-Za-z0-9_\-]{8,}"),
    re.compile(r"\bxox[a-z]?-?[A-Za-z0-9\-]*"),
    re.compile(r"\bAKIA[0-9A-Z]{12,}\b"),
    re.compile(r"\bBearer\s+\S+", re.I),
    re.compile(r"\b(?:token|secret|password|passwd|api[_-]?key|apikey)\b\s*[=:]\s*\S+", re.I),
    re.compile(r"\b[0-9a-fA-F]{32,}\b"),
    re.compile(r"(?=[A-Za-z0-9+/=]*\d)(?=[A-Za-z0-9+/=]*[A-Za-z])[A-Za-z0-9+/=]{32,}"),
]
MASK = "***"


def redact(text):
    for rx in REDACTIONS:
        text = rx.sub(MASK, text)
    return text


# ---- file discovery --------------------------------------------------------------------
def allowed_name(name):
    base = name.lower()
    if SKIP_NAME.search(base):
        return False
    return os.path.splitext(base)[1] not in SKIP_EXT


def _walk(root, recursive, match):
    """Yield absolute file paths under root accepted by match(relpath_posix, name)."""
    if not os.path.isdir(root):
        return
    for dirpath, dirnames, filenames in os.walk(root, followlinks=False):
        dirnames[:] = sorted(d for d in dirnames
                             if d.lower() not in SKIP_DIRS and not os.path.islink(os.path.join(dirpath, d))
                             and not SKIP_NAME.search(d))
        for fn in sorted(filenames):
            full = os.path.join(dirpath, fn)
            if os.path.islink(full) or not allowed_name(fn):
                continue
            rel = os.path.relpath(full, root).replace("\\", "/")
            if match(rel, fn):
                yield full
        if not recursive:
            break


def repo_files(repo):
    """Tracked-doc locations of the repository (relative posix path -> absolute)."""
    out = {}

    def add(sub, recursive, match):
        base = os.path.join(repo, sub) if sub else repo
        for full in _walk(base, recursive, match):
            rel = os.path.relpath(full, repo).replace("\\", "/")
            out[rel] = full

    suffix = lambda exts: (lambda rel, fn: os.path.splitext(fn)[1].lower() in exts)
    add("", False, suffix({".md"}))
    add("docs", True, suffix(DOC_SUFFIXES))
    add("handoffs", True, suffix(DOC_SUFFIXES))
    add(".claude/rules", True, suffix({".md"}))
    add(".claude/agents", True, suffix({".md"}))
    add(".claude/skills", True, suffix({".md"}))
    add("scripts", False, suffix({".md"}))
    add("android", True, suffix({".md"}))
    add("evals", False, suffix({".md"}))
    add("deploy", True, lambda rel, fn: fnmatch.fnmatch(fn.lower(), "readme*.md"))
    return out


def parse_extra(spec):
    m = re.match(r"^(docs|sessions|memory):(.*)$", spec)
    if m:
        return m.group(1), m.group(2)
    low = spec.lower()
    return ("memory" if "memory" in low else "sessions"), spec


def extra_files(area, root):
    exts = {".md"} if area == "memory" else {".md", ".txt"}
    return {os.path.join(root, os.path.relpath(f, root)).replace("\\", "/"): f
            for f in _walk(root, False, lambda rel, fn: os.path.splitext(fn)[1].lower() in exts)}


# ---- chunking --------------------------------------------------------------------------
HEADING = re.compile(r"^(#{1,6})\s+(.*\S)\s*$")


def chunk_text(text, is_md):
    """Return list of (start_line_1based, heading, text)."""
    lines = text.splitlines()
    sections = []  # (start_idx, heading, [lines])
    cur_head, cur_start, cur = "", 0, []
    in_fence = False
    for i, line in enumerate(lines):
        if is_md:
            if line.lstrip().startswith("```"):
                in_fence = not in_fence
            m = None if in_fence else HEADING.match(line)
            if m:
                if cur:
                    sections.append((cur_start, cur_head, cur))
                cur_head, cur_start, cur = m.group(2), i, [line]
                continue
        cur.append(line)
    if cur:
        sections.append((cur_start, cur_head, cur))
    chunks = []
    for start, head, sec in sections:
        for off in range(0, len(sec), WINDOW):
            part = sec[off:off + WINDOW]
            body = "\n".join(part)
            if body.strip():
                chunks.append((start + off + 1, head, body))
    return chunks


# ---- index -----------------------------------------------------------------------------
def guard_db_path(db):
    local = os.environ.get("LOCALAPPDATA", "")
    if local:
        real = os.path.normcase(os.path.abspath(os.path.join(local, "RyzhukAssistant")))
        if os.path.normcase(os.path.abspath(db)).startswith(real + os.sep):
            raise SystemExit("refused: the index must not live in the real assistant data dir")


def open_db(db):
    guard_db_path(db)
    os.makedirs(os.path.dirname(os.path.abspath(db)), exist_ok=True)
    con = sqlite3.connect(db)
    con.execute("CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT)")
    row = con.execute("SELECT v FROM meta WHERE k='schema'").fetchone()
    if row is not None and row[0] != SCHEMA_VERSION:
        con.execute("DROP TABLE IF EXISTS files")
        con.execute("DROP TABLE IF EXISTS chunks")
        con.execute("DELETE FROM meta")
    con.execute("CREATE TABLE IF NOT EXISTS files(path TEXT PRIMARY KEY, area TEXT, hash TEXT)")
    con.execute("CREATE VIRTUAL TABLE IF NOT EXISTS chunks USING fts5("
                "path UNINDEXED, area UNINDEXED, line UNINDEXED, heading, text, "
                "tokenize=\"unicode61 tokenchars '_'\")")
    con.execute("INSERT OR REPLACE INTO meta VALUES('schema', ?)", (SCHEMA_VERSION,))
    con.commit()
    return con


def read_text(full):
    with open(full, "rb") as fh:
        raw = fh.read(MAX_FILE_BYTES + 1)
    if len(raw) > MAX_FILE_BYTES or b"\x00" in raw[:4096]:
        return None, None
    return raw, raw.decode("utf-8", errors="replace")


def build(db, repo, extras, out=None):
    t0 = time.time()
    con = open_db(db)
    wanted = {}  # key -> (area, full)
    for rel, full in repo_files(repo).items():
        wanted[rel] = ("docs", full)
    for spec in extras:
        area, root = parse_extra(spec)
        for key, full in extra_files(area, root).items():
            wanted[key] = (area, full)
    known = {p: h for p, h in con.execute("SELECT path, hash FROM files")}
    changed = 0
    for key, (area, full) in wanted.items():
        try:
            raw, text = read_text(full)
        except OSError:
            continue
        if raw is None:
            continue
        digest = hashlib.sha256(raw).hexdigest()
        if known.get(key) == digest:
            continue
        con.execute("DELETE FROM chunks WHERE path = ?", (key,))
        is_md = full.lower().endswith(".md")
        for line, head, body in chunk_text(text, is_md):
            con.execute("INSERT INTO chunks(path, area, line, heading, text) VALUES(?,?,?,?,?)",
                        (key, area, line, head, body))
        con.execute("INSERT OR REPLACE INTO files VALUES(?,?,?)", (key, area, digest))
        changed += 1
    for gone in set(known) - set(wanted):
        con.execute("DELETE FROM chunks WHERE path = ?", (gone,))
        con.execute("DELETE FROM files WHERE path = ?", (gone,))
        changed += 1
    con.commit()
    files = con.execute("SELECT COUNT(*) FROM files").fetchone()[0]
    chunks = con.execute("SELECT COUNT(*) FROM chunks").fetchone()[0]
    con.close()
    print("docs-search build: files=%d chunks=%d changed=%d seconds=%.2f"
          % (files, chunks, changed, time.time() - t0), file=out or sys.stdout)


# ---- query -----------------------------------------------------------------------------
def fts_query(terms):
    """Quote every whitespace-separated term so FTS operators are literals."""
    parts = ['"%s"' % t.replace('"', '""') for t in terms.split() if t.strip('"')]
    return " ".join(parts)


def snippet_for(body, terms, line0, context):
    lines = body.splitlines()
    words = [w.strip('"').lower() for w in terms.split() if w.strip('"')]
    hit = 0
    for i, ln in enumerate(lines):
        low = ln.lower()
        if any(w in low for w in words):
            hit = i
            break
    lo, hi = max(0, hit - context), min(len(lines), hit + context + 1)
    snip = redact(" ".join(s.strip() for s in lines[lo:hi]))
    snip = re.sub(r"\s+", " ", snip).strip()
    if len(snip) > SNIPPET_MAX:
        snip = snip[:SNIPPET_MAX - 3] + "..."
    return line0 + hit, snip


def query(db, repo, extras, terms, area, limit, context):
    if not os.path.exists(db):
        build(db, repo, extras, out=sys.stderr)  # keep stdout hits-only
    q = fts_query(terms)
    if not q:
        print("no terms")
        return 0
    con = open_db(db)
    sql = ("SELECT path, line, heading, text FROM chunks WHERE chunks MATCH ?"
           + ("" if area == "all" else " AND area = ?") + " ORDER BY bm25(chunks) LIMIT ?")
    params = [q] + ([] if area == "all" else [area]) + [max(1, limit)]
    try:
        rows = con.execute(sql, params).fetchall()
    except sqlite3.OperationalError as e:
        print("query error: %s" % redact(str(e)))
        return 1
    finally:
        pass
    con.close()
    out, used = [], 0
    for path, line0, head, body in rows:
        line, snip = snippet_for(body, terms, int(line0), max(0, context))
        h = redact(head)[:60]
        entry = "%s:%d  [%s]  %s" % (path, line, h, snip)
        if used + len(entry) + 1 > OUTPUT_CAP:
            break
        out.append(entry)
        used += len(entry) + 1
    if not out:
        print("no hits")
    else:
        print("\n".join(out))
    return 0


def main(argv=None):
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser(prog="docs-search")
    sub = ap.add_subparsers(dest="cmd", required=True)
    default_repo = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    for name in ("build", "query"):
        p = sub.add_parser(name)
        p.add_argument("--repo", default=default_repo)
        p.add_argument("--db", default=DEFAULT_DB)
        p.add_argument("--extra-root", action="append", default=None,
                       help="[docs|sessions|memory:]PATH, repeatable; replaces the defaults")
        if name == "query":
            p.add_argument("terms")
            p.add_argument("--area", choices=AREAS, default="all")
            p.add_argument("--limit", type=int, default=10)
            p.add_argument("--context", type=int, default=1)
    a = ap.parse_args(argv)
    extras = a.extra_root if a.extra_root is not None else DEFAULT_EXTRA
    if a.cmd == "build":
        build(a.db, a.repo, extras)
        return 0
    return query(a.db, a.repo, extras, a.terms, a.area, a.limit, a.context)


if __name__ == "__main__":
    sys.exit(main())
