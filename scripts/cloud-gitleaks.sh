#!/usr/bin/env bash
# Cloud runs: install the real gitleaks (pinned version + sha256) and scan task commits before any push.
#   bash scripts/cloud-gitleaks.sh install        download/verify/install gitleaks, set core.hooksPath scripts/hooks
#   bash scripts/cloud-gitleaks.sh scan <base>    gitleaks over <base>..HEAD, config read from <base>'s tree only
# Version = the one the local closers are measured with (scripts/cloud-merge.ps1, "measured with 8.30.1").
# Checksum source: https://github.com/gitleaks/gitleaks/releases/download/v8.30.1/gitleaks_8.30.1_checksums.txt
set -euo pipefail

VERSION="8.30.1"
ASSET="gitleaks_${VERSION}_linux_x64.tar.gz"
PINNED_SHA256="551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb"
OFFICIAL_URL="https://github.com/gitleaks/gitleaks/releases/download/v${VERSION}/${ASSET}"

# Test seams (scripts/tests/gitleakscloud1-selftest.sh only): asset URL and target dir; the sha override
# is honoured only together with an asset URL override, so the real download is always checked against the literal.
URL="${GITLEAKS_ASSET_URL:-$OFFICIAL_URL}"
EXPECT_SHA="$PINNED_SHA256"
if [ -n "${GITLEAKS_ASSET_URL:-}" ] && [ -n "${GITLEAKS_TEST_SHA256:-}" ]; then EXPECT_SHA="$GITLEAKS_TEST_SHA256"; fi
TARGET="${GITLEAKS_INSTALL_DIR:-$HOME/.local/bin}"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

cmd_install() {
  if [ -z "${GITLEAKS_INSTALL_DIR:-}" ] && command -v gitleaks >/dev/null 2>&1 \
     && gitleaks version 2>/dev/null | grep -qx "$VERSION"; then
    echo "gitleaks $VERSION already on PATH"
  else
    curl -fsSL --retry 3 -o "$tmp/$ASSET" "$URL" || { echo "GITLEAKS DOWNLOAD FAILED"; exit 1; }
    local got
    got="$(sha256sum "$tmp/$ASSET" | cut -d' ' -f1)"
    if [ "$got" != "$EXPECT_SHA" ]; then
      echo "GITLEAKS CHECKSUM MISMATCH"
      exit 1
    fi
    mkdir -p "$tmp/x" "$TARGET"
    tar -xzf "$tmp/$ASSET" -C "$tmp/x" gitleaks
    install -m 0755 "$tmp/x/gitleaks" "$TARGET/gitleaks"
    if [ -z "${GITLEAKS_ASSET_URL:-}" ]; then
      "$TARGET/gitleaks" version | grep -qx "$VERSION" || { rm -f "$TARGET/gitleaks"; echo "GITLEAKS VERSION MISMATCH"; exit 1; }
    fi
    echo "gitleaks installed in $TARGET"
  fi
  git config core.hooksPath scripts/hooks 2>/dev/null || true
}

cmd_scan() {
  local base="${1:-}"
  [ -n "$base" ] || { echo "usage: cloud-gitleaks.sh scan <base>"; exit 2; }
  export PATH="$HOME/.local/bin:$PATH"
  command -v gitleaks >/dev/null 2>&1 || { echo "GITLEAKS NOT INSTALLED (run: bash scripts/cloud-gitleaks.sh install)"; exit 1; }
  local src base_sha tip
  src="$(git rev-parse --show-toplevel)"
  base_sha="$(git rev-parse --verify "${base}^{commit}")"
  tip="$(git rev-parse --verify HEAD)"
  # Config from <base>'s tree (never the branch's own .gitleaks.toml); built-in defaults when absent.
  if git cat-file -e "${base_sha}:.gitleaks.toml" 2>/dev/null; then
    git show "${base_sha}:.gitleaks.toml" > "$tmp/gitleaks.toml"
  else
    printf '[extend]\nuseDefault = true\n' > "$tmp/gitleaks.toml"
  fi
  # Merge commits show no diff in `git log -p`, so a secret added while resolving a merge would pass: refuse them.
  if [ -n "$(git rev-list --merges "${base_sha}..${tip}")" ]; then
    echo "GITLEAKS SCAN REFUSED: merge commit in ${base}..HEAD (rebase onto the base, keep the branch linear)"
    exit 1
  fi
  # gitleaks reads .gitleaksignore from --gitleaks-ignore-path (default "." = the current directory): point it at a
  # dir holding only <base>'s own file, and run from a neutral dir, so nothing the branch carries can suppress a finding.
  mkdir -p "$tmp/ign"
  if git cat-file -e "${base_sha}:.gitleaksignore" 2>/dev/null; then
    git show "${base_sha}:.gitleaksignore" > "$tmp/ign/.gitleaksignore"
  fi
  cd "$tmp/ign"
  git clone --quiet --no-checkout "$src" "$tmp/scan"
  git -C "$tmp/scan" fetch --quiet "$src" "$base_sha" "$tip"
  git -C "$tmp/scan" update-ref refs/scan/base "$base_sha"
  git -C "$tmp/scan" update-ref refs/scan/tip "$tip"
  gitleaks git "$tmp/scan" --log-opts="${base_sha}..${tip}" --config "$tmp/gitleaks.toml" \
    --gitleaks-ignore-path "$tmp/ign" --redact --no-banner --ignore-gitleaks-allow
}

case "${1:-}" in
  install) cmd_install ;;
  scan) shift; cmd_scan "$@" ;;
  *) echo "usage: cloud-gitleaks.sh install | scan <base>"; exit 2 ;;
esac
