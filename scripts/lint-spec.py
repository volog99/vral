"""Mechanical pre-check of a LACUNE spec against LACUNE-comune.md and LACUNE-confini.md.

Usage: python -I scripts/lint-spec.py <spec.md> [--base <ref>] [--owns L1,L35] [--uses L31,L32] [--percorsi-only]
Prints one FAIL line per problem, then SPEC OK or SPEC FAIL (exit 1).
--owns: confini lines the spec owns; every interface of those lines must show all its members.
--uses: confini lines the spec reads; each must be cited and its interface named.
--percorsi-only: only the size check and the «Percorsi e consumatori» check (specs dated from 2026-11-28 under
docs/superpowers/specs/), for new-style specs that have no LACUNE headings.
"""
import argparse
import os
import posixpath
import re
import subprocess
import sys

MAX_BYTES = 30720
CONFINI = "docs/research/briefs/LACUNE-confini.md"
HEADINGS = ["## Rapporti con codice", "## 1. Decisioni", "## 2. Requisiti", "## 3. Pezzi", "## 4. Flusso",
            "## 5. Difese", "## 6. Errori", "## 7. Test", "## 8. Rischi", "## 9. Fasi", "## 10. Da verificare",
            "## 11. Punti aperti", "## 12. Approvazione", "## Storico"]
ALLOWED_PREFIXES = ("docs/superpowers/specs/", "docs/cloud-reports/", "docs/research/briefs/CER-consolidamento.md")
# Bare owner decisions (D5, D1-D13): owner decisions are OD1-OD13; parent decisions are qualified (CUR D2, TAC-D4).
BARE_D = re.compile(r"(?<![A-Z]{3} )(?<![A-Z]{3}-)(?<![A-Z]{2}-)(?<![A-Z]{2} )(?<![A-Z]{3}\*\* )(?<![A-Z]{2}\*\* )"
                    r"(?<!D\d-)(?<!D\d\d-)(?<!D\d…)(?<!D\d\d…)(?<!D\d, )(?<!D\d\d, )\bD(1[0-3]|[1-9])\b")
OLD_RANGE = re.compile(r"\bL1-L3[0-4]\b")
# PROC1127E: «Percorsi e consumatori» is mandatory in specs dated on or after this day (file name prefix YYYY-MM-DD).
PERCORSI_FROM = "2026-11-28"  # compared as a string: an impossible date such as 2026-11-31 is still checked
PERCORSI_HEADING = re.compile(r"^##[ \t]+(?:\d+\.?[ \t]+)?Percorsi e consumatori[ \t]*$", re.M | re.I)
# a route: verb + path, a backticked /path, or a bare path of two or more segments (/approvals/{id}/deny; not src/a/b.cs, not a URL)
HTTP_ROUTE = re.compile(r"\b(?:GET|POST|PUT|PATCH|DELETE)[ \t]+/|`/[^`\s]+`|(?<![\w/.:~])/[a-z][\w-]*/[\w{}./:-]+", re.I)


def needs_percorsi(path):
    """True for docs/superpowers/specs/YYYY-MM-DD-*.md dated on or after PERCORSI_FROM (any separator, any case, any cwd)."""
    parts = posixpath.normpath(os.path.abspath(path.replace("\\", "/")).replace("\\", "/")).split("/")
    if len(parts) < 4 or [x.lower() for x in parts[-4:-1]] != ["docs", "superpowers", "specs"]:
        return False
    m = re.match(r"(\d{4}-\d{2}-\d{2})-", parts[-1])
    return bool(m) and m.group(1) >= PERCORSI_FROM


def blank_keep_lines(m):
    return re.sub(r"[^\n]", "", m.group(0))


def strip_hidden(text):
    """Drop fenced code blocks (marker plus optional language word only) and real HTML comments; newlines are kept."""
    text = re.sub(r"^[ \t]*(`{3,}|~{3,})[ \t]*[\w+#.-]*[ \t]*$\n.*?(?:^[ \t]*\1[ \t]*$|\Z)", blank_keep_lines, text,
                  flags=re.M | re.S)
    return re.sub(r"(`+)[^\n]*?\1|<!--.*?(?:-->|\Z)", lambda m: m.group(0) if m.group(1) else blank_keep_lines(m), text, flags=re.S)


def percorsi_fails(text):
    """FAIL lines for the «Percorsi e consumatori» section: present, non-empty, TrustRouteTable on every line naming a route."""
    text = strip_hidden(text)
    m = PERCORSI_HEADING.search(text)
    if not m:
        return ["section missing: ## Percorsi e consumatori (who reads every new type, route, table, flag, counter; "
                "TrustRouteTable row per route)"]
    nxt = re.search(r"^#{1,2}[ \t]", text[m.end():], re.M)
    body = text[m.end():m.end() + nxt.start()] if nxt else text[m.end():]
    if not body.strip():
        return ["section empty: ## Percorsi e consumatori"]
    first = text.count("\n", 0, m.end()) + 1
    return [f"Percorsi e consumatori line {first + i}: route without TrustRouteTable row"
            for i, row in enumerate(body.split("\n")) if HTTP_ROUTE.search(row) and "TrustRouteTable" not in row]


def interfaces_by_line(confini_text):
    """Map Lnn -> list of (interface, member names) from the 'firma minima' table."""
    out = {}
    for row in confini_text.splitlines():
        m = re.match(r"\|\s*`(\w+)`\s*\((L\d+)\)\s*\|([^|]*)\|", row)
        if not m:
            continue
        name, line, members = m.group(1), m.group(2), m.group(3)
        names = []
        for chunk in re.findall(r"`([^`]+)`", members):
            head = chunk.split("(")[0].strip()
            words = re.findall(r"[A-Za-z_]\w*", head)
            if words:
                names.append(words[-1])
        out.setdefault(line, []).append((name, names))
    return out


def section(text, start, end):
    i = text.find(start)
    if i < 0:
        return ""
    j = text.find(end, i + len(start)) if end else -1
    return text[i:j] if j > 0 else text[i:]


def order_warnings(text):
    """Numbering out of order (requirements, S, Q, D, §10 items) and test names repeated in §7."""
    out = []
    defs = re.findall(r"^(?:\s*[-*]\s*|\|\s*)\**([A-Z]{2,4})-([SQD]?)(\d+)\b", text, re.M)
    if defs:
        prefixes = [p for p, _, _ in defs]
        own = max(set(prefixes), key=prefixes.count)
        seen = {}
        for p, kind, n in defs:
            if p != own:
                continue
            last = seen.get(kind, 0)
            if int(n) <= last:
                out.append(f"{own}-{kind}{n} defined after {own}-{kind}{last}: keep the numbering in order")
            seen[kind] = max(last, int(n))
    s10 = section(text, "## 10. Da verificare", "## 11.")
    nums = [int(n) for n in re.findall(r"^(\d+)\. ", s10, re.M)]
    if nums and nums != list(range(1, len(nums) + 1)):
        out.append(f"§10 items numbered {nums}: number them 1..{len(nums)} in order")
    s7 = section(text, "## 7. Test", "## 8.")
    tests = re.findall(r"`([A-Z]\w*_\w+)`", s7)
    for t in sorted({t for t in tests if tests.count(t) > 1}):
        out.append(f"test '{t}' listed more than once in §7")
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("spec")
    ap.add_argument("--base")
    ap.add_argument("--owns", default="")
    ap.add_argument("--uses", default="")
    ap.add_argument("--percorsi-only", action="store_true")
    a = ap.parse_args()
    fails = []
    raw = open(a.spec, "rb").read()
    text = raw.decode("utf-8")
    if len(raw) > MAX_BYTES:
        fails.append(f"size {len(raw)} > {MAX_BYTES}")
    if a.percorsi_only:
        if needs_percorsi(a.spec):
            fails += percorsi_fails(text)
        for f in fails:
            print("FAIL", f)
        print("SPEC OK" if not fails else f"SPEC FAIL ({len(fails)})")
        return 0 if not fails else 1
    pos = -1
    for h in HEADINGS:
        k = text.find("\n" + h)
        if k < 0:
            fails.append(f"heading missing: {h}")
        elif k < pos:
            fails.append(f"heading out of order: {h}")
        else:
            pos = k
    k12, kst = text.find("\n## 12. Approvazione"), text.find("\n## Storico")
    for m in re.finditer(r"^## .*$", text, re.M):
        if m.group(0).startswith("## Fonti") and 0 <= k12 < m.start() < kst:
            continue  # sources right before Storico are accepted
        if PERCORSI_HEADING.match(m.group(0)):
            continue  # accepted anywhere (PROC1127E)
        if not m.group(0).startswith(tuple(HEADINGS)):
            ln = text.count("\n", 0, m.start()) + 1
            fails.append(f"line {ln}: extra heading '{m.group(0)}' (sources go in '### Fonti' at the end of §10)")
    k = text.find("\n## Storico")
    if k >= 0 and re.search(r"^#{2,} ", text[k + 11:], re.M):
        fails.append("heading after '## Storico' (Storico is the last section)")
    if needs_percorsi(a.spec):
        fails += percorsi_fails(text)
    for field in ("Data", "Stato", "Autore"):
        if not re.search(rf"\|\s*\**{field}\**\s*\|", text):
            fails.append(f"header field missing: {field}")
    for m in re.finditer(r"(?<!O)\bD1-D13\b", text):
        ln = text.count("\n", 0, m.start()) + 1
        fails.append(f"line {ln}: old owner range 'D1-D13' (now OD1-OD13)")
    warns = []
    for m in BARE_D.finditer(text):
        ln = text.count("\n", 0, m.start()) + 1
        if text[m.start() - 3:m.start()] != "13-" and not text.startswith("D1-D13", m.start()):
            warns.append(f"line {ln}: '{m.group(0)}' not qualified: if owner decision write OD{m.group(1)}")
    for m in OLD_RANGE.finditer(text):
        ln = text.count("\n", 0, m.start()) + 1
        fails.append(f"line {ln}: old confini range '{m.group(0)}' (now L1-L35)")
    warns += order_warnings(text)
    q = section(text, "## 11. Punti aperti", "## 12.")
    if q and not (re.search(r"\bp\s*[=≈~]?\s*0[.,]\d", q) or re.search(r"\|\s*p\s*\|", q)):
        fails.append("§11 without a predicted answer with p (e.g. p=0.7)")
    confini = open(CONFINI, encoding="utf-8").read() if os.path.exists(CONFINI) else ""
    ifaces = interfaces_by_line(confini)
    owns = [x for x in a.owns.split(",") if x]
    uses = [x for x in a.uses.split(",") if x]
    for line in owns + uses:
        if not re.search(rf"\b{line}\b", text):
            fails.append(f"confini line {line} never cited")
    for line in uses:
        for name, _ in ifaces.get(line, []):
            if name not in text:
                fails.append(f"{line}: interface {name} not named")
    for line in owns:
        for name, members in ifaces.get(line, []):
            if name not in text:
                fails.append(f"{line}: owned interface {name} not defined")
            for mem in members:
                if not re.search(rf"\b{mem}\b", text):
                    fails.append(f"{line}: {name} member '{mem}' missing (firma minima)")
    if a.base:
        r = subprocess.run(["git", "diff", "--name-only", f"{a.base}...HEAD"], capture_output=True, text=True)
        for path in r.stdout.split():
            if not path.startswith(ALLOWED_PREFIXES):
                fails.append(f"touched outside the spec: {path}")
    for w in warns:
        print("WARN", w)
    for f in fails:
        print("FAIL", f)
    print("SPEC OK" if not fails else f"SPEC FAIL ({len(fails)})")
    return 0 if not fails else 1


if __name__ == "__main__":
    sys.exit(main())
