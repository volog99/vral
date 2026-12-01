#!/usr/bin/env bash
# Second secret scanner over git history (TruffleHog), offline: --no-verification means no detected value is sent to any service.
#   bash scripts/trufflehog-scan.sh install        download/verify/install trufflehog (pinned version + sha256)
#   bash scripts/trufflehog-scan.sh scan <base>    trufflehog over <base>..HEAD; exit 0 clean, 1 found, 2 usage/install error
# Checksum source: https://github.com/trufflesecurity/trufflehog/releases/download/v3.99.7/trufflehog_3.99.7_checksums.txt
set -euo pipefail

VERSION="3.99.7"
ASSET="trufflehog_${VERSION}_linux_amd64.tar.gz"
PINNED_SHA256="bdbea0508e439b144f49de14e775908de5f902f3d14ea7ae8354bae72b0b72ef"
OFFICIAL_URL="https://github.com/trufflesecurity/trufflehog/releases/download/v${VERSION}/${ASSET}"

# Test seams (scripts/tests/trufflehog-scan-selftest.ps1 only): asset URL and target dir; the sha override
# is honoured only together with an asset URL override, so the real download is always checked against the literal.
# Either override is refused without a test install dir, or with one that resolves to $HOME/.local/bin,
# so the real install never uses them.
if { [ -n "${TRUFFLEHOG_ASSET_URL:-}" ] || [ -n "${TRUFFLEHOG_TEST_SHA256:-}" ]; } \
   && { [ -z "${TRUFFLEHOG_INSTALL_DIR:-}" ] \
        || [ "$(realpath -m "$TRUFFLEHOG_INSTALL_DIR")" = "$(realpath -m "$HOME/.local/bin")" ]; }; then
  echo "TRUFFLEHOG TEST OVERRIDE REFUSED: TRUFFLEHOG_ASSET_URL/TRUFFLEHOG_TEST_SHA256 need TRUFFLEHOG_INSTALL_DIR"
  exit 2
fi
URL="${TRUFFLEHOG_ASSET_URL:-$OFFICIAL_URL}"
EXPECT_SHA="$PINNED_SHA256"
if [ -n "${TRUFFLEHOG_ASSET_URL:-}" ] && [ -n "${TRUFFLEHOG_TEST_SHA256:-}" ]; then EXPECT_SHA="$TRUFFLEHOG_TEST_SHA256"; fi
TARGET="${TRUFFLEHOG_INSTALL_DIR:-$HOME/.local/bin}"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

cmd_install() {
  if [ -z "${TRUFFLEHOG_INSTALL_DIR:-}" ] && [ -x "$TARGET/trufflehog" ] \
     && "$TARGET/trufflehog" --version 2>&1 | grep -qx "trufflehog $VERSION"; then
    echo "trufflehog $VERSION already installed"
    return 0
  fi
  curl -fsSL --retry 3 -o "$tmp/$ASSET" "$URL" || { echo "TRUFFLEHOG DOWNLOAD FAILED"; exit 2; }
  local got
  got="$(sha256sum "$tmp/$ASSET" | cut -d' ' -f1)"
  if [ "$got" != "$EXPECT_SHA" ]; then
    echo "TRUFFLEHOG CHECKSUM MISMATCH"
    exit 2
  fi
  mkdir -p "$tmp/x" "$TARGET"
  tar -xzf "$tmp/$ASSET" -C "$tmp/x" trufflehog || { echo "TRUFFLEHOG EXTRACT FAILED"; exit 2; }
  install -m 0755 "$tmp/x/trufflehog" "$TARGET/trufflehog.new"
  if [ -z "${TRUFFLEHOG_ASSET_URL:-}" ] && ! "$TARGET/trufflehog.new" --version 2>&1 | grep -qx "trufflehog $VERSION"; then
    rm -f "$TARGET/trufflehog.new"
    echo "TRUFFLEHOG VERSION MISMATCH"
    exit 2
  fi
  mv -f "$TARGET/trufflehog.new" "$TARGET/trufflehog"
  echo "trufflehog installed in $TARGET"
}

cmd_scan() {
  local base="${1:-}"
  [ -n "$base" ] || { echo "usage: trufflehog-scan.sh scan <base-ref>"; exit 2; }
  local base_sha src
  base_sha="$(git rev-parse --verify "${base}^{commit}" 2>/dev/null)" || { echo "BASE REF NOT FOUND: $base"; exit 2; }
  src="$(git rev-parse --show-toplevel)"
  # `git log -p` shows no diff for merge commits, so content added while resolving a merge would pass unscanned: refuse them.
  if [ -n "$(git rev-list --merges "${base_sha}..HEAD")" ]; then
    echo "TRUFFLEHOG SCAN REFUSED: merge commit in ${base}..HEAD (keep the branch linear)"
    exit 2
  fi
  local args=(git "file://$src" --since-commit "$base_sha" --branch HEAD --no-verification --no-ignore-tag --fail --no-update --no-color)
  # Print mode never scans, so it must not exit 0 (0 means clean).
  if [ "${TRUFFLEHOG_PRINT_CMD:-}" = "1" ]; then echo "trufflehog ${args[*]}"; exit 3; fi
  # Only the pinned binary at its absolute path runs: never another trufflehog found in PATH.
  local bin="$TARGET/trufflehog" ver
  [ -x "$bin" ] || { echo "TRUFFLEHOG NOT INSTALLED in $TARGET (run: bash scripts/trufflehog-scan.sh install)"; exit 2; }
  ver="$("$bin" --version 2>&1)" || true
  [ "$ver" = "trufflehog $VERSION" ] || { echo "TRUFFLEHOG VERSION MISMATCH (want $VERSION; run: bash scripts/trufflehog-scan.sh install)"; exit 2; }
  local rc=0
  "$bin" "${args[@]}" >"$tmp/out.txt" 2>"$tmp/err.txt" || rc=$?
  # Never echo the raw secret: keep only locator lines (detector, commit, file, line).
  grep -E '^(Detector Type|Decoder Type|Commit|File|Line|Email|Timestamp):' "$tmp/out.txt" || true
  case "$rc" in
    0) echo "TRUFFLEHOG CLEAN"; exit 0 ;;
    183) echo "TRUFFLEHOG FOUND SECRETS (values not printed)"; exit 1 ;;
    *) echo "TRUFFLEHOG ERROR (exit $rc)"; tail -n 5 "$tmp/err.txt" | cut -c1-200; exit 2 ;;
  esac
}

case "${1:-}" in
  install) cmd_install ;;
  scan) shift; cmd_scan "${1:-}" ;;
  *) echo "usage: trufflehog-scan.sh install | scan <base-ref>"; exit 2 ;;
esac
