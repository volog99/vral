#!/usr/bin/env bash
# Cloud (Linux) push of the current task branch, scanned and pushed as ONE step (DEC-043, PROCESSO.md §6).
# Usage, from the checkout whose current branch is the one to push:  bash scripts/cloud-push-task.sh
# 1. The current branch must be task/<name> (letters, digits, . _ -): never main, never a detached HEAD.
# 2. The HEAD sha is captured once; scripts/cloud-gitleaks.sh scans origin/main..HEAD (fail-closed).
# 3. The push sends exactly that sha to refs/heads/<branch>, plain (never forced); if HEAD moved meanwhile, stop.
# Exit: 0 pushed, 1 scan or push failed, 2 refused (wrong branch, moved HEAD).
set -euo pipefail
branch=$(git symbolic-ref --quiet --short HEAD || true)
if [[ ! "$branch" =~ ^task/[A-Za-z0-9._-]+$ ]]; then
    echo "REFUSED: current branch '${branch:-detached}' is not task/<name>; nothing pushed" >&2
    exit 2
fi
sha=$(git rev-parse --verify HEAD)
# The scanner comes from origin/main, never from the branch being scanned: a batch commit that edits it cannot switch off its own scan.
scanner=$(mktemp)
trap 'rm -f "$scanner"' EXIT
if ! git show origin/main:scripts/cloud-gitleaks.sh > "$scanner"; then
    echo "REFUSED: scripts/cloud-gitleaks.sh not found on origin/main; nothing pushed" >&2
    exit 2
fi
if ! bash "$scanner" scan origin/main; then
    echo "STOP: gitleaks scan failed for $branch at ${sha:0:12}; nothing pushed" >&2
    exit 1
fi
if [ "$(git rev-parse --verify HEAD)" != "$sha" ]; then
    echo "REFUSED: HEAD moved during the scan; nothing pushed" >&2
    exit 2
fi
git push -q origin "$sha:refs/heads/$branch"
echo "PUSHED $branch ${sha:0:12} (scanned origin/main..${sha:0:12})"
