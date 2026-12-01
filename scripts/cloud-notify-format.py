#!/usr/bin/env python3
"""Format one cloud-notify message as Telegram HTML (stdlib only, no network, no secrets).

Usage: cloud-notify-format.py KIND TASK HHMM < body   -> prints the HTML chunks (each <= 3800 chars) separated by NUL bytes.
Nothing is dropped: a long body is split on line boundaries into numbered parts. The body is untrusted text:
it is HTML-escaped first and only this script adds tags.
"""
import html
import re
import sys

LIMIT = 3800
PIECE = 600  # raw characters per rendered piece; escaping (x5 at worst) stays far below LIMIT
KINDS = {"ACK": ("\U0001F535", "AVVIATA"), "REPORT": ("\U0001F7E2", "RAPPORTO"), "BLOCKED": ("\U0001F534", "BLOCCATA"),
         "INFO": ("ℹ️", "INFO"), "BLOCCO": ("\U0001F534", "BLOCCO"), "CHIUSA": ("\U0001F7E2", "TASK CHIUSA"),
         "ALLARME": ("\U0001F6A8", "ALLARME")}
RED = re.compile(r"\b(REJECT\w*|BLOCKED|FAIL(?:ED|URE)?|ERROR|DENIED|crash\w*|high finding)\b", re.I)
AMBER = re.compile(r"\b(UNVERIFIED|not run|skipped|open findings?|RESTA|REMAINING|risk|WARN\w*)\b", re.I)
GREEN = re.compile(r"\b(APPROVE\w*|PASS(?:ED)?|OK|DONE|FATTO|clean|green)\b", re.I)
PASSFAIL = re.compile(r"Failed:?\s*([0-9]+)", re.I)
KEYVAL = re.compile(r"^([A-Za-z][A-Za-z0-9 /_-]{1,28}):\s+(.+)$")
SEP = "━" * 14
# Telegram report v2 (docs/process/RAPPORTO-SCHEMA.md): fixed Italian sections, in this order
SECTIONS = {"ESITO": "\U0001F3C1", "SERVE DA TE": "\U0001F449", "COSA È CAMBIATO": "\U0001F4E6", "CRITERI": "\U0001F3AF",
            "VERIFICHE": "\U0001F9EA", "REVISIONE": "\U0001F50D", "SEGRETI": "\U0001F510",
            "PROSSIMO PASSO": "➡️", "NOTA": "\U0001F4AC"}
REQUIRED = ("ESITO", "SERVE DA TE")
STATUS_LEAD = ("\U0001F534", "\U0001F7E1", "\U0001F7E2", "✅", "ℹ️", "▫️", "⚠️")


def mark(line):
    """Status emoji for one already-escaped line, '' when neutral (red wins over amber over green).
    Identifier-like tokens (test names, paths) and 'Failed: 0' never count as a status word."""
    m = PASSFAIL.search(line)
    if m and m.group(1) != "0":
        return "\U0001F534 "
    line = PASSFAIL.sub("", line)
    line = " ".join(t for t in line.split() if not re.search(r"[_/\\.]", t.strip(".,;:()")))
    if RED.search(line):
        return "\U0001F534 "
    if AMBER.search(line):
        return "\U0001F7E1 "
    if GREEN.search(line):
        return "✅ "
    return ""


def code(s):
    return re.sub(r"`([^`\n]+)`", r"<code>\1</code>", s)


def render(line):
    raw = line.rstrip()
    if not raw.strip():
        return ""
    return code(render_plain(html.escape(raw, quote=False)))


def render_plain(esc):
    h = re.match(r"^(#{1,6})\s+(.*)$", esc)
    if h:
        title = h.group(2)
        key = title.split(":", 1)[0].strip().upper()
        return "\n<b>" + SECTIONS.get(key, "\U0001F4CC") + " " + title + "</b>"
    if esc.lstrip().startswith(STATUS_LEAD):
        return esc
    num = re.match(r"^(\d{1,2})[.):]?\s+([^\d\s].*)$", esc)
    if num:
        return "▫️ <b>" + num.group(1) + "</b> " + mark(esc) + num.group(2)
    kv = KEYVAL.match(esc)
    if kv:
        return mark(esc) + "<b>" + kv.group(1) + ":</b> " + kv.group(2)
    if re.match(r"^\s*[-*]\s+", esc):
        return "• " + mark(esc) + re.sub(r"^\s*[-*]\s+", "", esc)
    return mark(esc) + esc


def missing_sections(body):
    """Required v2 section names absent from the body's `## ` headings (empty list = ok)."""
    found = {re.sub(r"^#+\s*", "", l).split(":", 1)[0].strip().upper() for l in body.splitlines() if l.startswith("#")}
    return [r for r in REQUIRED if r not in found]


def build(kind, task, hhmm, body, suffix="Z"):
    icon, label = KINDS.get(kind.upper(), ("⚪", html.escape(kind.upper())))
    who = " · <code>%s</code>" % html.escape(task) if task else ""
    head = "%s <b>%s</b>%s · %s%s\n%s" % (icon, label, who, html.escape(hhmm), suffix, SEP)
    lines = []
    for raw in body.splitlines():
        # cut the RAW line first and render each piece on its own: a cut can never land inside a tag or entity
        for i in range(0, max(len(raw), 1), PIECE):
            piece = raw[i:i + PIECE]
            r = render(piece)
            lines.append(r if len(r) <= LIMIT - 300 else html.escape(piece, quote=False))
    while lines and not lines[0]:
        lines.pop(0)
    while lines and not lines[-1]:
        lines.pop()
    chunks, cur = [], head
    for p in lines:
        if len(cur) + len(p) + 1 > LIMIT:
            chunks.append(cur)
            cur = ""
            if not p:
                continue
        cur += ("\n" if cur else "") + p
    chunks.append(cur)
    if len(chunks) == 1 and task:
        chunks[0] += "\n" + SEP + "\n<i>%s</i>" % html.escape(task)
    if len(chunks) > 1:
        n = len(chunks)
        chunks = [c + "\n" + SEP + "\n<i>parte %d/%d · %s</i>" % (i + 1, n, html.escape(task or kind.lower()))
                  for i, c in enumerate(chunks)]
    return chunks


def main(argv):
    if argv[:1] == ["--check"]:
        sys.stdin.reconfigure(encoding="utf-8", errors="replace")
        miss = missing_sections(sys.stdin.read())
        print(" ".join(miss))
        return
    kind, task, hhmm = (argv + ["INFO", "?", "00:00"][len(argv):])[:3]
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
    sys.stdout.reconfigure(encoding="utf-8")
    # every part ends with NUL, so an empty output means "no parts" and the shell falls back to plain text
    sys.stdout.write("".join(c + "\0" for c in build(kind, task, hhmm, sys.stdin.read())))


if __name__ == "__main__":
    main(sys.argv[1:])
