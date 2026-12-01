#!/usr/bin/env bash
# GITLEAKSCLOUD1 self-test for scripts/cloud-gitleaks.sh (throwaway dirs only; scan cases need the real gitleaks,
# installed into the temp dir through the script itself when it is not on PATH).
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/../cloud-gitleaks.sh"
prompt="$here/../../docs/process/cloud-prompt.md"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
fail=0
rc=0
out=""
t() { # name, bash [[ ]] expression evaluated in this scope
  if eval "[[ $2 ]]"; then echo "PASS $1"; else echo "FAIL $1"; fail=1; fi
}
scan_rc() { ( cd "$1" && bash "$script" scan origin/main >/dev/null 2>&1 ); rc=$?; }

# ---- criterion 1: checksum enforcement (fake tarball served from a file:// URL) ----
mkdir -p "$tmp/fake" "$tmp/work"
printf '#!/bin/sh\necho fake\n' > "$tmp/fake/gitleaks"
chmod +x "$tmp/fake/gitleaks"
tar -czf "$tmp/good.tar.gz" -C "$tmp/fake" gitleaks
good_sha="$(sha256sum "$tmp/good.tar.gz" | cut -d' ' -f1)"
cp "$tmp/good.tar.gz" "$tmp/bad.tar.gz"
printf 'x' >> "$tmp/bad.tar.gz"

cd "$tmp/work" || exit 1
out="$(GITLEAKS_ASSET_URL="file://$tmp/good.tar.gz" GITLEAKS_TEST_SHA256="$good_sha" GITLEAKS_INSTALL_DIR="$tmp/ok" bash "$script" install 2>&1)"; rc=$?
t "1a good tarball with matching hash installs" '$rc -eq 0 && -x "$tmp/ok/gitleaks"'

out="$(GITLEAKS_ASSET_URL="file://$tmp/bad.tar.gz" GITLEAKS_TEST_SHA256="$good_sha" GITLEAKS_INSTALL_DIR="$tmp/t1" bash "$script" install 2>&1)"; rc=$?
t "1b tampered tarball: non-zero, one MISMATCH line, no binary" '$rc -ne 0 && "$out" == "GITLEAKS CHECKSUM MISMATCH" && ! -e "$tmp/t1/gitleaks"'

out="$(GITLEAKS_ASSET_URL="file://$tmp/good.tar.gz" GITLEAKS_INSTALL_DIR="$tmp/t2" bash "$script" install 2>&1)"; rc=$?
t "1c wrong pinned hash (no test override): non-zero, one MISMATCH line, no binary" '$rc -ne 0 && "$out" == "GITLEAKS CHECKSUM MISMATCH" && ! -e "$tmp/t2/gitleaks"'

# ---- real gitleaks for the scan cases ----
if ! command -v gitleaks >/dev/null 2>&1; then
  GITLEAKS_INSTALL_DIR="$tmp/realbin" bash "$script" install >/dev/null 2>&1
  export PATH="$tmp/realbin:$PATH"
fi

mkgit() { git -c init.defaultBranch=main init -q "$1" && git -C "$1" config user.email t@t && git -C "$1" config user.name t; }
secret="ghp_$(LC_ALL=C tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 36)"
plant() { printf 'token = "%s"\n' "$secret" > "$1/leak.txt"; git -C "$1" add -A; git -C "$1" commit -q -m plant; }

# ---- criterion 2: planted secret fails, clean branch passes ----
r="$tmp/repo2"; mkgit "$r"
echo hi > "$r/a.txt"; git -C "$r" add -A; git -C "$r" commit -q -m base
git -C "$r" update-ref refs/remotes/origin/main HEAD
git -C "$r" checkout -q -b clean; echo more >> "$r/a.txt"; git -C "$r" commit -q -am clean
scan_rc "$r"
t "2a clean branch: scan exits 0" '$rc -eq 0'
git -C "$r" checkout -q -b leaky; plant "$r"
scan_rc "$r"
t "2b planted secret: scan exits non-zero" '$rc -ne 0'

# ---- criterion 3: branch-supplied config / ignore file never applies ----
r="$tmp/repo3"; mkgit "$r"
echo hi > "$r/a.txt"; git -C "$r" add -A; git -C "$r" commit -q -m base
git -C "$r" update-ref refs/remotes/origin/main HEAD
git -C "$r" checkout -q -b evil
printf '[extend]\nuseDefault = true\n[allowlist]\nregexes = [".*"]\npaths = [".*"]\n' > "$r/.gitleaks.toml"
plant "$r"
scan_rc "$r"
t "3a branch .gitleaks.toml allowlisting everything: scan still fails" '$rc -ne 0'
rm "$r/.gitleaks.toml"; printf 'leak.txt:github-pat:1\n' > "$r/.gitleaksignore"; git -C "$r" add -A; git -C "$r" commit -q -m ign
scan_rc "$r"
t "3b committed .gitleaksignore (file fingerprint): scan still fails" '$rc -ne 0'
printf '%s:leak.txt:github-pat:1\n' "$(git -C "$r" rev-parse HEAD~1)" > "$r/.gitleaksignore"; git -C "$r" commit -q -am ign2
scan_rc "$r"
t "3c committed .gitleaksignore (commit fingerprint): scan still fails" '$rc -ne 0'
git -C "$r" reset -q --hard HEAD~2; printf 'leak.txt:github-pat:1\n' > "$r/.gitleaksignore"
scan_rc "$r"
t "3d untracked .gitleaksignore in the worktree: scan still fails" '$rc -ne 0'

# base config applies: a base-tree allowlist for the planted file makes the same branch pass
r="$tmp/repo3e"; mkgit "$r"
printf '[extend]\nuseDefault = true\n[allowlist]\npaths = ["leak\\\\.txt"]\n' > "$r/.gitleaks.toml"
git -C "$r" add -A; git -C "$r" commit -q -m base
git -C "$r" update-ref refs/remotes/origin/main HEAD
git -C "$r" checkout -q -b b; plant "$r"
scan_rc "$r"
t "3e config from the base tree applies (allowlisted path passes)" '$rc -eq 0'

# ---- merge commits are refused (no diff in git log -p) ----
r="$tmp/repo4"; mkgit "$r"
echo hi > "$r/a.txt"; git -C "$r" add -A; git -C "$r" commit -q -m base
git -C "$r" update-ref refs/remotes/origin/main HEAD
git -C "$r" checkout -q -b side; echo s > "$r/s.txt"; git -C "$r" add -A; git -C "$r" commit -q -m side
git -C "$r" checkout -q main; echo m > "$r/m.txt"; git -C "$r" add -A; git -C "$r" commit -q -m m
git -C "$r" checkout -q -b b; git -C "$r" merge -q --no-ff side -m merge
out="$(cd "$r" && bash "$script" scan origin/main 2>&1)"; rc=$?
t "4 merge commit in range: scan refused" '$rc -ne 0 && "$out" == GITLEAKS\ SCAN\ REFUSED*'

# ---- criterion 5: prompt wording ----
grep -q 'cloud-gitleaks.sh scan' "$prompt"; t "5a prompt names cloud-gitleaks.sh scan" '$? -eq 0'
grep -q 'cloud-gitleaks.sh install' "$prompt"; t "5b prompt names cloud-gitleaks.sh install" '$? -eq 0'
grep -q 'regex scan' "$prompt"; t "5c prompt has no regex-scan fallback" '$? -ne 0'

if [ "$fail" -eq 0 ]; then echo "ALL PASS"; exit 0; fi
echo "SOME FAILED"; exit 1
