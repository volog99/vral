#!/usr/bin/env bash
# Runs one hook script from .claude/hooks with whichever PowerShell is installed (pwsh on Linux, powershell on Windows),
# stdin and exit code passed through. No interpreter, or a script name that is not a plain *.ps1 file name: exit 0 (fail open).
# Usage: run-ps.sh <hook-script.ps1>
name="${1:-}"
case "$name" in
  ""|*/*|*\\*|.*|*[!A-Za-z0-9._-]*) exit 0 ;;
  *.ps1) ;;
  *) exit 0 ;;
esac
dir="${CLAUDE_PROJECT_DIR:-$(cd "$(dirname "$0")/../.." && pwd)}/.claude/hooks"
[ -f "$dir/$name" ] || exit 0
if command -v pwsh >/dev/null 2>&1; then ps=pwsh
elif command -v powershell >/dev/null 2>&1; then ps=powershell
else exit 0; fi
exec "$ps" -NoProfile -File "$dir/$name"
