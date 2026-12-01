#!/usr/bin/env bash
# Cloud (Linux) integration of one task worktree into the batch branch, followed by a build of the batch (DEC-043, DEC-044).
# Why: on 2026-11-21 two separately green tasks (COORD8 test rig, COORD12A ledger constructor) left the batch unbuildable
# because nobody built the batch after each integration. This makes the build part of the integration step.
# Usage, from the batch checkout (current branch = the batch):  bash scripts/cloud-integrate.sh <worktree> <message-file>
# Exit: 0 integrated and the batch builds; 1 integration or build failed (the batch commit stays: fix it before pushing); 2 bad call.
set -euo pipefail
[ $# -eq 2 ] || { echo "usage: bash scripts/cloud-integrate.sh <worktree> <message-file>" >&2; exit 2; }
wt=$1; msg=$2
batch=$(git symbolic-ref --quiet --short HEAD || true)
[[ "$batch" =~ ^task/[A-Za-z0-9._-]+$ ]] || { echo "REFUSED: current branch '${batch:-detached}' is not task/<batch>" >&2; exit 2; }
[ -f "$msg" ] || { echo "REFUSED: message file $msg not found" >&2; exit 2; }
out=$(powershell -NoProfile -File scripts/integrate-task.ps1 -Worktree "$wt" -Into "$batch" -Message "$msg" 2>&1) || true
echo "$out" | tail -4
echo "$out" | grep -q '^INTEGRATED ' || { echo "STOP: integration of $wt did not complete; resolve on the task branch and rerun" >&2; exit 1; }
if powershell -NoProfile -File scripts/verify.ps1 -Stage build 2>&1 | grep -E '^BUILD (PASS|FAIL)' | tee /dev/stderr | grep -q '^BUILD PASS'; then
    echo "BATCH BUILD PASS $batch $(git rev-parse --short HEAD)"
else
    echo "BATCH BUILD FAIL $batch: fix the batch before pushing or integrating anything else" >&2
    exit 1
fi
