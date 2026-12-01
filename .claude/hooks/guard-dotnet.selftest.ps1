# Self-test for guard-dotnet.ps1: feeds PreToolUse payloads and checks the exit code. Prints PASS/FAIL, exit 1 on any FAIL.
# HOOK1 cases: text that only MENTIONS dotnet build/test (commit message, heredoc body, echo) is not a command; real chained commands still block.
$hook = Join-Path $PSScriptRoot 'guard-dotnet.ps1'
$hostDll = 'Ryzhuk.Assistant.' + 'Host'
$nl = "`n"
$cases = @(
    @{ Cmd = 'dotnet build Ryzhuk.Assistant.sln'; Exit = 2 }
    @{ Cmd = 'dotnet test --no-build'; Exit = 2 }
    @{ Cmd = 'dotnet build -v q'; Exit = 2 }
    @{ Cmd = 'dotnet restore Ryzhuk.Assistant.sln'; Exit = 0 }
    @{ Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build'; Exit = 0 }
    @{ Cmd = 'dotnet test; echo verify.ps1'; Exit = 2 }
    @{ Cmd = 'git status'; Exit = 0 }
    @{ Cmd = 'dotnet.exe build'; Exit = 2 }
    @{ Cmd = 'dotnet.exe test --no-build'; Exit = 2 }
    @{ Cmd = "powershell -NoProfile -File scripts/verify.ps1`ndotnet test"; Exit = 2 }
    @{ Cmd = 'powershell -Command "dotnet test -v q" # verify.ps1'; Exit = 2 }
    @{ Cmd = 'pwsh -c "dotnet test" -File x/verify.ps1'; Exit = 2 }
    @{ Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build; dotnet test'; Exit = 2 }
    @{ Cmd = 'powershell -NoProfile -File scripts/verify.ps1 && dotnet build'; Exit = 2 }
    @{ Cmd = 'dotnet build-server shutdown'; Exit = 0 }
    @{ Cmd = "dotnet run --project src/$hostDll -- serve"; Exit = 2 }
    # git commit message argument
    @{ Name = 'commit-msg'; Cmd = 'git commit -m "fix: flaky dotnet test"'; Exit = 0 }
    @{ Name = 'commit-msg-long'; Cmd = 'git commit --message "run dotnet build first"'; Exit = 0 }
    @{ Name = 'commit-msg-single'; Cmd = "git commit -am 'dotnet test is slow'"; Exit = 0 }
    @{ Name = 'commit-msg-two-m'; Cmd = 'git commit -m "a" -m "dotnet build notes"'; Exit = 0 }
    @{ Name = 'commit-msg-chained-real'; Cmd = 'git commit -m "x" && dotnet test'; Exit = 2 }
    @{ Name = 'commit-msg-subst'; Cmd = 'git commit -m "$(dotnet test)"'; Exit = 2 }
    @{ Name = 'commit-msg-backslash-quote'; Cmd = 'git commit -m "a\" ; dotnet test ; echo \"b"'; Exit = 2 }
    @{ Name = 'commit-msg-quote-smuggle'; Cmd = "git commit -F 'a -m `"' ; dotnet test ; echo '`"'"; Exit = 2 }
    # heredoc bodies
    @{ Name = 'heredoc-msg'; Cmd = "git commit -m `"`$(cat <<'EOF'${nl}fix: dotnet build in CI${nl}${nl}body dotnet test${nl}EOF${nl})`""; Exit = 0 }
    @{ Name = 'heredoc-msg-crlf'; Cmd = "git commit -m `"`$(cat <<'EOF'`r`nfix: dotnet build`r`nEOF`r`n)`""; Exit = 0 }
    @{ Name = 'heredoc-cat'; Cmd = "cat <<'EOF'${nl}dotnet test${nl}EOF"; Exit = 0 }
    @{ Name = 'heredoc-cat-redirect'; Cmd = "cat > notes.txt <<'EOF'${nl}run dotnet build${nl}EOF"; Exit = 2 }    # HOOK1-fix2: a heredoc that writes a file keeps its body visible
    @{ Name = 'heredoc-bash'; Cmd = "bash <<'EOF'${nl}dotnet test${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-pipe-sh'; Cmd = "cat <<'EOF' | sh${nl}dotnet test${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-python'; Cmd = "python <<'EOF'${nl}import os; os.system('dotnet test')${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-pwsh-c'; Cmd = "pwsh -c - <<'EOF'${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-unquoted-subst'; Cmd = "cat <<EOF${nl}`$(dotnet test)${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-then-real'; Cmd = "cat <<'EOF'${nl}hello${nl}EOF${nl}dotnet test"; Exit = 2 }
    @{ Name = 'heredoc-opener-chain'; Cmd = "cat <<'EOF'; dotnet test${nl}hello${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-unterminated'; Cmd = "cat <<'EOF'${nl}dotnet test"; Exit = 2 }
    @{ Name = 'heredoc-shift-not-heredoc'; Cmd = "echo `$((1<<n))${nl}dotnet test${nl}n"; Exit = 2 }
    # HOOK1-fix1: heredoc blanking only for Bash with an allowlisted consumer and a well-formed delimiter
    @{ Name = 'heredoc-comment-opener'; Cmd = "true # <<EOF${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-in-commit-msg-quote'; Cmd = "git commit -m `"fix <<EOF`"${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-comment-opener-pwsh'; Cmd = "true # <<EOF${nl}dotnet build${nl}EOF"; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'heredoc-in-commit-msg-quote-pwsh'; Cmd = "git commit -m `"fix <<EOF`"${nl}dotnet build${nl}EOF"; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'heredoc-cat-pwsh-no-heredocs'; Cmd = "cat <<'EOF'${nl}dotnet test${nl}EOF"; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'heredoc-cat-no-tool-name'; Cmd = "cat <<'EOF'${nl}dotnet test${nl}EOF"; Tool = 'none'; Exit = 2 }
    @{ Name = 'heredoc-delim-dash-suffix'; Cmd = "cat <<EOF-X${nl}EOF-X${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-delim-quoted-suffix'; Cmd = "cat <<'EOF'X${nl}EOFX${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-dot-source-stdin'; Cmd = ". /dev/stdin <<'EOF'${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-source-stdin'; Cmd = "source /dev/stdin <<'EOF'${nl}dotnet test${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-pipe-SHELL-var'; Cmd = "cat <<'EOF' | `$SHELL${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-pipe-quoted-bash'; Cmd = "cat <<'EOF' | b''ash${nl}dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-write-then-bash'; Cmd = "cat > x.sh <<'EOF'${nl}dotnet build${nl}EOF${nl}bash x.sh"; Exit = 2 }
    @{ Name = 'heredoc-write-then-dotslash'; Cmd = "cat > x.sh <<'EOF'${nl}dotnet build${nl}EOF${nl}chmod +x x.sh${nl}./x.sh"; Exit = 2 }
    @{ Name = 'heredoc-write-then-name-only'; Cmd = "cat <<'EOF' > run.cmd${nl}dotnet test${nl}EOF${nl}run.cmd"; Exit = 2 }
    @{ Name = 'heredoc-tee-then-sh'; Cmd = "tee x.sh <<'EOF'${nl}dotnet test${nl}EOF${nl}sh x.sh"; Exit = 2 }
    @{ Name = 'heredoc-then-dot-source'; Cmd = "cat > x.sh <<'EOF'${nl}dotnet test${nl}EOF${nl}. ./x.sh"; Exit = 2 }
    @{ Name = 'heredoc-cat-var-target'; Cmd = "cat > `$f <<'EOF'${nl}dotnet test${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-second-heredoc-on-line'; Cmd = "cat <<A <<'B'${nl}x${nl}A${nl}dotnet build${nl}B"; Exit = 2 }
    @{ Name = 'heredoc-commit-F-stdin'; Cmd = "git commit -F - <<'EOF'${nl}fix: dotnet test flakes${nl}EOF"; Exit = 0 }
    @{ Name = 'heredoc-tee-file'; Cmd = "tee notes.txt <<'EOF'${nl}run dotnet test${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-tee-stdout'; Cmd = "tee <<'EOF'${nl}run dotnet test${nl}EOF"; Exit = 0 }
    @{ Name = 'heredoc-cat-then-git-status'; Cmd = "cat <<'EOF'${nl}dotnet build${nl}EOF${nl}git status"; Exit = 0 }
    @{ Name = 'heredoc-commit-msg-then-chain'; Cmd = "git commit -m `"`$(cat <<'EOF'${nl}fix${nl}EOF${nl}) ; dotnet build ; echo `""; Exit = 2 }
    # HOOK1-fix2: allowlist of the other lines; a heredoc may write a file that a later non-listed runner executes
    @{ Name = 'heredoc-write-makefile-make'; Cmd = "cat > Makefile <<'EOF'${nl}b:${nl}`tdotnet build${nl}EOF${nl}make b"; Exit = 2 }
    @{ Name = 'heredoc-write-packagejson-npm'; Cmd = "cat > package.json <<'EOF'${nl}{`"scripts`":{`"b`":`"dotnet build`"}}${nl}EOF${nl}npm run b"; Exit = 2 }
    @{ Name = 'heredoc-write-githook-commit'; Cmd = "cat > .git/hooks/pre-commit <<'EOF'${nl}dotnet build${nl}EOF${nl}git commit -m x"; Exit = 2 }
    @{ Name = 'heredoc-write-dotdot-path'; Cmd = "cat > /tmp/../tmp/b <<'EOF'${nl}dotnet build${nl}EOF${nl}/tmp/b"; Exit = 2 }
    @{ Name = 'heredoc-write-then-backtick-cat'; Cmd = "cat > /tmp/b <<'EOF'${nl}dotnet build${nl}EOF${nl}``cat /tmp/b``"; Exit = 2 }
    @{ Name = 'heredoc-plain-then-make'; Cmd = "cat <<'EOF'${nl}dotnet build${nl}EOF${nl}make b"; Exit = 2 }
    @{ Name = 'heredoc-plain-then-npm'; Cmd = "cat <<'EOF'${nl}dotnet build${nl}EOF${nl}npm run b"; Exit = 2 }
    @{ Name = 'heredoc-plain-then-backtick'; Cmd = "cat <<'EOF'${nl}dotnet build${nl}EOF${nl}echo ``cat /tmp/b``"; Exit = 2 }
    @{ Name = 'heredoc-plain-then-chain-git'; Cmd = "cat <<'EOF'${nl}dotnet build${nl}EOF${nl}git status ; make b"; Exit = 2 }
    @{ Name = 'heredoc-open-quote-before'; Cmd = "echo `"${nl}cat <<'EOF'${nl}`"; dotnet build; echo `"${nl}EOF"; Exit = 2 }
    @{ Name = 'heredoc-plain-then-git-and-echo'; Cmd = "# note${nl}git add -A${nl}cat <<'EOF'${nl}dotnet build${nl}EOF${nl}${nl}echo done${nl}git status"; Exit = 0 }
    @{ Name = 'heredoc-commit-wrapper-then-push'; Cmd = "git add -A${nl}git commit -m `"`$(cat <<'EOF'${nl}fix: dotnet build${nl}EOF${nl})`"${nl}git push"; Exit = 0 }
    # bare echo / printf / Write-Output
    @{ Name = 'echo-dq'; Cmd = 'echo "dotnet build is blocked"'; Exit = 0 }
    @{ Name = 'echo-bare'; Cmd = 'echo dotnet test'; Exit = 0 }
    @{ Name = 'write-output'; Cmd = "Write-Output 'dotnet test'"; Exit = 0 }
    @{ Name = 'printf'; Cmd = "printf '%s' 'dotnet build'"; Exit = 0 }
    @{ Name = 'echo-then-real'; Cmd = 'echo "x" ; dotnet test'; Exit = 2 }
    @{ Name = 'echo-and-real'; Cmd = 'echo "x" && dotnet build'; Exit = 2 }
    @{ Name = 'echo-subst'; Cmd = 'echo "$(dotnet test)"'; Exit = 2 }
    @{ Name = 'echo-subst-bare'; Cmd = 'echo $(dotnet test)'; Exit = 2 }
    @{ Name = 'echo-backtick'; Cmd = 'echo `dotnet test`'; Exit = 2 }
    @{ Name = 'echo-pipe-sh'; Cmd = 'echo "dotnet test" | sh'; Exit = 2 }
    @{ Name = 'echo-newline-real'; Cmd = "echo `"x`"${nl}dotnet test"; Exit = 2 }
    @{ Name = 'echo-ps-doubled-quote'; Cmd = "Write-Output 'a'' ; dotnet test ; ''b'"; Exit = 2 }
    @{ Name = 'powershell-command-raw'; Cmd = 'powershell -Command "dotnet test"'; Exit = 2 }
    # PROC-AUDIT-FIX Q8: dotnet build/test counts only at a command position (segment start, after a wrapper word, quoted wrapper argument, path
    # separator); the words inside data (a report written by heredoc, a grep pattern, mid-sentence text) are not a command
    @{ Name = 'pos-report-heredoc-file'; Cmd = "cat > report.md <<'EOF'${nl}echo the gate runs dotnet test on CI${nl}EOF"; Exit = 0 }    # round 3: a written file is text only if EVERY body line is a plain echo/git line
    @{ Name = 'r3-prose-heredoc-file'; Cmd = "cat > report.md <<'EOF'${nl}the gate runs dotnet test on CI${nl}EOF"; Exit = 2 }
    @{ Name = 'pos-grep-quoted'; Cmd = 'grep -n "dotnet test" docs/process/PROCESSO.md'; Exit = 0 }
    @{ Name = 'pos-rg-single-quoted'; Cmd = "rg 'dotnet build' docs"; Exit = 0 }
    @{ Name = 'pos-grep-pipe-head'; Cmd = 'grep -rn "dotnet build" docs | head -5'; Exit = 0 }
    @{ Name = 'pos-select-string-pwsh'; Cmd = 'Select-String -Path x.md -Pattern "dotnet test"'; Tool = 'PowerShell'; Exit = 0 }
    @{ Name = 'pos-printf-redirect-midtext'; Cmd = "printf 'use dotnet test here' > n.txt${nl}git status"; Exit = 0 }
    @{ Name = 'pos-heredoc-file-midtext-crlf'; Cmd = "cat > r.md <<'EOF'`r`necho never run dotnet build raw`r`nEOF"; Exit = 0 }
    @{ Name = 'pos-non-ascii-grep'; Cmd = ('grep -n "' + [char]0xE8 + ' dotnet test" f.md'); Exit = 0 }
    @{ Name = 'pos-grep-then-real'; Cmd = 'grep "x" f; dotnet test'; Exit = 2 }
    @{ Name = 'pos-grep-pipe-sh'; Cmd = 'grep -n "dotnet test" f | sh'; Exit = 2 }
    @{ Name = 'pos-grep-subst'; Cmd = 'grep "$(dotnet test)" f'; Exit = 2 }
    @{ Name = 'pos-echo-redirect-then-run'; Cmd = "echo `"dotnet test`" > x.sh${nl}bash x.sh"; Exit = 2 }
    @{ Name = 'pos-env-assign'; Cmd = 'FOO=1 dotnet test'; Exit = 2 }
    @{ Name = 'pos-env-word'; Cmd = 'env FOO=1 dotnet build'; Exit = 2 }
    @{ Name = 'pos-sudo'; Cmd = 'sudo dotnet build'; Exit = 2 }
    @{ Name = 'pos-time'; Cmd = 'time dotnet test'; Exit = 2 }
    @{ Name = 'pos-timeout'; Cmd = 'timeout 60 dotnet test'; Exit = 2 }
    @{ Name = 'pos-nohup-bg'; Cmd = 'nohup dotnet test &'; Exit = 2 }
    @{ Name = 'pos-xargs'; Cmd = 'echo x | xargs -n1 dotnet test'; Exit = 2 }
    @{ Name = 'pos-cd-and'; Cmd = 'cd src && dotnet test'; Exit = 2 }
    @{ Name = 'pos-paren'; Cmd = '(dotnet build)'; Exit = 2 }
    @{ Name = 'pos-brace'; Cmd = '{ dotnet test; }'; Exit = 2 }
    @{ Name = 'pos-if-then'; Cmd = 'if true; then dotnet test; fi'; Exit = 2 }
    @{ Name = 'pos-call-operator-pwsh'; Cmd = '& dotnet test'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'pos-bash-c-quoted'; Cmd = 'bash -c "dotnet test"'; Exit = 2 }
    @{ Name = 'pos-bash-lc-unquoted'; Cmd = 'bash -lc dotnet test'; Exit = 2 }
    @{ Name = 'pos-cmd-c'; Cmd = 'cmd /c dotnet build'; Exit = 2 }
    @{ Name = 'pos-pwsh-command-unquoted'; Cmd = 'powershell -NoProfile -Command dotnet test'; Exit = 2 }
    @{ Name = 'pos-full-path'; Cmd = 'C:\Program Files\dotnet\dotnet.exe test'; Exit = 2 }
    @{ Name = 'pos-full-path-quoted'; Cmd = '"C:\Program Files\dotnet\dotnet.exe" build'; Exit = 2 }
    @{ Name = 'pos-unix-path'; Cmd = '/usr/bin/dotnet test'; Exit = 2 }
    @{ Name = 'pos-json-quoted-script'; Cmd = "cat > package.json <<'EOF'${nl}{`"b`":`"dotnet build`"}${nl}EOF${nl}npm run b"; Exit = 2 }
    @{ Name = 'pos-multiline-quoted-arg'; Cmd = "bash -c `"${nl}dotnet test${nl}`""; Exit = 2 }
    @{ Name = 'pos-crlf-second-line'; Cmd = "git status`r`ndotnet test"; Exit = 2 }
    @{ Name = 'pos-uppercase'; Cmd = 'DOTNET TEST'; Exit = 2 }
    # PROC-AUDIT-FIX M1 (re-review): allowlist, not denylist. The words count as data ONLY when the segment starts with a closed-set command that
    # never executes its arguments; every wrapper the guard does not know keeps blocking (fail closed).
    @{ Name = 'm1-find-exec'; Cmd = 'find . -maxdepth 0 -exec dotnet build \;'; Exit = 2 }
    @{ Name = 'm1-winpty'; Cmd = 'winpty dotnet build'; Exit = 2 }
    @{ Name = 'm1-time-p'; Cmd = 'time -p dotnet build'; Exit = 2 }
    @{ Name = 'm1-timeout-opts'; Cmd = 'timeout -k 5 -s KILL 600 dotnet test'; Exit = 2 }
    @{ Name = 'm1-sudo-many-opts'; Cmd = 'sudo -E -H -n -k -- dotnet build'; Exit = 2 }
    @{ Name = 'm1-env-many-opts'; Cmd = 'env -u A -u B -u C dotnet build'; Exit = 2 }
    @{ Name = 'm1-git-bisect-run'; Cmd = 'git bisect run dotnet test'; Exit = 2 }
    @{ Name = 'm1-uv-run'; Cmd = 'uv run dotnet build'; Exit = 2 }
    @{ Name = 'm1-exec-a'; Cmd = 'exec -a x dotnet build'; Exit = 2 }
    @{ Name = 'm1-command-p'; Cmd = 'command -p dotnet test'; Exit = 2 }
    @{ Name = 'm1-strace'; Cmd = 'strace -f dotnet build'; Exit = 2 }
    @{ Name = 'm1-ionice'; Cmd = 'ionice -c3 dotnet build'; Exit = 2 }
    @{ Name = 'm1-watch'; Cmd = 'watch -n 5 dotnet test'; Exit = 2 }
    @{ Name = 'm1-pwsh-dot-source'; Cmd = '. dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'm1-pwsh-start-nonewwindow'; Cmd = 'start -NoNewWindow -Wait dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    # more unknown wrappers and look-alike heads
    @{ Name = 'm1-find-exec-plus'; Cmd = 'find . -exec dotnet test +'; Exit = 2 }
    @{ Name = 'm1-xargs-like-parallel'; Cmd = 'parallel dotnet test ::: a b'; Exit = 2 }
    @{ Name = 'm1-git-alias-head'; Cmd = 'git -c alias.t="!dotnet test" t'; Exit = 2 }
    @{ Name = 'm1-git-show-head'; Cmd = 'git show dotnet test'; Exit = 2 }
    @{ Name = 'm1-var-prefix-echo'; Cmd = 'FOO=1 echo dotnet test'; Exit = 2 }
    @{ Name = 'm1-rg-pre'; Cmd = 'rg --pre "dotnet build" x docs'; Exit = 2 }
    @{ Name = 'm1-rg-pre-eq'; Cmd = 'rg --pre="dotnet test" x docs'; Exit = 2 }
    @{ Name = 'm1-git-grep-pager'; Cmd = "git grep -O'dotnet test' x"; Exit = 2 }
    @{ Name = 'm1-echo-then-find'; Cmd = 'echo ok && find . -exec dotnet build {} +'; Exit = 2 }
    @{ Name = 'm1-grep-then-winpty-newline'; Cmd = "grep x f${nl}winpty dotnet build"; Exit = 2 }
    @{ Name = 'm1-pwsh-call-dot'; Cmd = 'Write-Host x; . dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    # hostile fake heredoc regions: an earlier open quote / a foreign heredoc / a nested opener must not turn a real command into body text
    @{ Name = 'm1-fake-region-open-quote'; Cmd = "echo `"${nl}cat > r.md <<'EOF'${nl}`"${nl}find . -exec dotnet build {} +${nl}EOF"; Exit = 2 }
    @{ Name = 'm1-fake-region-foreign-heredoc'; Cmd = "sort <<'A'${nl}cat > r.md <<'B'${nl}A${nl}find . -exec dotnet build {} +${nl}B"; Exit = 2 }
    @{ Name = 'm1-fake-region-nested-opener'; Cmd = "cat > r.md <<'A'${nl}cat > s.md <<'B'${nl}A${nl}find . -exec dotnet build {} +${nl}B"; Exit = 2 }
    @{ Name = 'm1-region-body-find-exec'; Cmd = "cat > r.md <<'EOF'${nl}find . -exec dotnet build {} +${nl}EOF"; Exit = 2 }
    @{ Name = 'm1-region-body-ionice'; Cmd = "cat > r.md <<'EOF'${nl}nice -n 5 dotnet build${nl}EOF"; Exit = 2 }
    @{ Name = 'm1-region-body-then-real'; Cmd = "cat > r.md <<'EOF'${nl}the gate runs dotnet test${nl}EOF${nl}winpty dotnet build"; Exit = 2 }
    # must-pass: segment starts with a closed-set non-executing command
    @{ Name = 'm1-ok-git-log-grep'; Cmd = 'git log --grep "dotnet build" -5'; Exit = 0 }
    @{ Name = 'm1-git-grep-blocks'; Cmd = 'git grep -n "dotnet test" docs'; Exit = 2 }    # round 3: git grep is not a closed-set head
    @{ Name = 'm1-ok-echo-then-grep'; Cmd = 'echo ok && grep -n "dotnet test" docs/x.md'; Exit = 0 }
    @{ Name = 'm1-ok-write-host-then-git'; Cmd = "Write-Host 'dotnet test is slow'${nl}git status"; Tool = 'PowerShell'; Exit = 0 }
    @{ Name = 'm1-ok-cat-mentions'; Cmd = "cat notes.md${nl}echo 'dotnet build'"; Exit = 0 }
    @{ Name = 'm1-ok-sls-alias'; Cmd = 'sls "dotnet test" docs/x.md'; Tool = 'PowerShell'; Exit = 0 }
    @{ Name = 'm1-ok-region-commit-body-nonplain'; Cmd = "git commit -m `"`$(cat <<'EOF'${nl}fix: dotnet build notes${nl}EOF${nl})`" && make b"; Exit = 0 }
    # PROC-AUDIT-FIX round 3 (reviewer's 53 hostile variants, every one that exited 0): must block
    @{ Name = 'r3-git-grep-O-attached'; Cmd = 'git grep -nO"dotnet test #" x'; Exit = 2 }
    @{ Name = 'r3-git-grep-open'; Cmd = 'git grep --open="dotnet test #" x'; Exit = 2 }
    @{ Name = 'r3-git-grep-open-files'; Cmd = 'git grep --open-files="dotnet test #" x'; Exit = 2 }
    @{ Name = 'r3-rg-pre-after-match'; Cmd = 'rg "dotnet build" --pre foo x'; Exit = 2 }
    @{ Name = 'r3-grep-long-option'; Cmd = 'grep --include=x "dotnet build" docs'; Exit = 2 }
    @{ Name = 'r3-bash-function-redefines-echo'; Cmd = 'echo() { "$@"; }; echo dotnet build'; Exit = 2 }
    @{ Name = 'r3-pwsh-function-redefines-write-host'; Cmd = 'function Write-Host { & $args[0] $args[1] }; Write-Host dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'r3-bash-function-keyword'; Cmd = 'function echo { "$@"; }; echo dotnet test'; Exit = 2 }
    @{ Name = 'r3-alias'; Cmd = 'alias echo=eval; echo dotnet build'; Exit = 2 }
    @{ Name = 'r3-set-alias'; Cmd = 'Set-Alias Write-Host iex; Write-Host dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'r3-new-alias'; Cmd = 'New-Alias echo Invoke-Item; echo dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'r3-set-item-alias'; Cmd = 'Set-Item alias:echo iex; echo dotnet build'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'r3-heredoc-file-winpty'; Cmd = "cat > x.sh <<'EOF'${nl}winpty dotnet build${nl}EOF${nl}./x.sh"; Exit = 2 }
    @{ Name = 'r3-heredoc-file-coproc'; Cmd = "cat > x.sh <<'EOF'${nl}coproc dotnet build${nl}EOF${nl}chmod +x x.sh && ./x.sh"; Exit = 2 }
    @{ Name = 'r3-heredoc-file-uv-run-dot'; Cmd = "cat > x.sh <<'EOF'${nl}uv run dotnet test${nl}EOF${nl}. ./x.sh"; Exit = 2 }
    @{ Name = 'r3-heredoc-tee-winpty'; Cmd = "tee x.sh <<'EOF'${nl}winpty dotnet build${nl}EOF${nl}./x.sh"; Exit = 2 }
    @{ Name = 'r3-heredoc-file-one-bad-line'; Cmd = "cat > x.sh <<'EOF'${nl}echo ok${nl}winpty dotnet build${nl}EOF${nl}./x.sh"; Exit = 2 }
    @{ Name = 'r3-heredoc-file-plain-then-real'; Cmd = "cat > r.md <<'EOF'${nl}echo never run dotnet test${nl}EOF${nl}winpty dotnet build"; Exit = 2 }
    @{ Name = 'r3-ok-rg-short-flags'; Cmd = 'rg -n -i "dotnet test" docs'; Exit = 0 }
    @{ Name = 'r3-ok-git-log-long-option'; Cmd = 'git log --oneline --grep "dotnet build" -3'; Exit = 0 }
    # VERIFYPIPE1: verify.ps1 output piped into another command hides the BUILD/TEST status (DEC-044)
    @{ Name = 'vp-pipe-tail'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build | tail -3'; Exit = 2 }
    @{ Name = 'vp-pipe-grep-2to1'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore 2>&1 | grep PASS'; Exit = 2 }
    @{ Name = 'vp-pipe-pwsh-path'; Cmd = '~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 -Stage test | head'; Exit = 2 }
    @{ Name = 'vp-pipe-after-cd'; Cmd = 'cd /w && powershell -NoProfile -File scripts/verify.ps1 -Stage build 2>&1 | tail -3'; Exit = 2 }
    @{ Name = 'vp-pipe-pipe-amp'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 |& tail'; Exit = 2 }
    @{ Name = 'vp-pipe-newline-second-line'; Cmd = "cd /w${nl}powershell -NoProfile -File scripts/verify.ps1 | tail"; Exit = 2 }
    @{ Name = 'vp-pipe-pwsh-tool'; Cmd = 'powershell -NoProfile -File scripts\verify.ps1 -Stage build | Select-Object -Last 3'; Tool = 'PowerShell'; Exit = 2 }
    @{ Name = 'vp-ok-alone'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build'; Exit = 0 }
    @{ Name = 'vp-ok-redirect'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build > /tmp/x.log 2>&1'; Exit = 0 }
    @{ Name = 'vp-ok-redirect-then-grep-pipe'; Cmd = "powershell -NoProfile -File scripts/verify.ps1 -Stage build > log 2>&1; grep -E 'PASS' log | tail -3"; Exit = 0 }
    @{ Name = 'vp-ok-redirect-and-grep-pipe'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Stage build > log 2>&1 && grep X log | head'; Exit = 0 }
    @{ Name = 'vp-ok-amp-redirect-then-pipe'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 &> log; grep X log | head'; Exit = 0 }
    @{ Name = 'vp-ok-or-then-pipe'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 || cat log | head'; Exit = 0 }
    @{ Name = 'vp-ok-unrelated-pipe'; Cmd = 'ls | head'; Exit = 0 }
    @{ Name = 'vp-ok-text-mention-grep'; Cmd = 'grep verify.ps1 NEXT.md | head'; Exit = 0 }
    @{ Name = 'vp-ok-commit-msg-mention'; Cmd = 'git commit -m "do not run verify.ps1 | tail"'; Exit = 0 }
    @{ Name = 'vp-ok-quoted-pipe-arg'; Cmd = 'powershell -NoProfile -File scripts/verify.ps1 -Filter "A|B" > log 2>&1'; Exit = 0 }
    # odd input: non-ASCII, NUL, very long
    @{ Name = 'non-ascii-msg'; Cmd = ('git commit -m "' + [char]0xE8 + [char]0x2615 + ' dotnet test"'); Exit = 0 }
    @{ Name = 'non-ascii-real'; Cmd = ('echo "' + [char]0xE8 + '" ; dotnet test'); Exit = 2 }
    @{ Name = 'nul-in-command'; Cmd = ('echo "a' + [char]0 + '" ; dotnet build'); Exit = 2 }
    @{ Name = 'long-message'; Cmd = ('git commit -m "' + ('x' * 200000) + ' dotnet test"'); Exit = 0 }
    @{ Name = 'long-real'; Cmd = (('echo ' + ('y' * 200000)) + ' ; dotnet build'); Exit = 2 }
)
$bad = 0
foreach ($c in $cases) {
    $tool = if ($c.Tool) { $c.Tool } else { 'Bash' }
    $pl = @{ tool_input = @{ command = $c.Cmd } }
    if ($tool -ne 'none') { $pl.tool_name = $tool }
    $json = $pl | ConvertTo-Json -Compress
    $json | & powershell -NoProfile -File $hook 2>$null | Out-Null
    $code = $LASTEXITCODE
    $ok = ($code -eq $c.Exit)
    if (-not $ok) { $bad++ }
    $label = if ($c.Name) { $c.Name } else { $c.Cmd }
    if ($label.Length -gt 80) { $label = $label.Substring(0, 80) }
    Write-Output ('{0} exit={1} want={2} :: {3}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $code, $c.Exit, ($label -replace '[\x00-\x1F]', ' '))
}
# Process v2 7b: input the hook cannot parse must not open the real-host rule (raw UTF-8 bytes on stdin).
function Raw([string]$raw) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$hook`""
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $b = (New-Object System.Text.UTF8Encoding($false)).GetBytes($raw)
    $p.StandardInput.BaseStream.Write($b, 0, $b.Length); $p.StandardInput.Close()
    $null = $p.StandardError.ReadToEnd(); $null = $p.StandardOutput.ReadToEnd(); $p.WaitForExit(); $p.ExitCode
}
$rawCases = @(
    @{ Name = 'raw-unreadable-host-run'; Raw = ('{"tool_input":{"command":"dotnet run --project src/' + $hostDll + ' -- serve"'); Exit = 2 }
    @{ Name = 'raw-command-not-a-string-host-run'; Raw = ('{"tool_input":{"command":["dotnet run --project src/' + $hostDll + ' -- serve"]}}'); Exit = 2 }
    @{ Name = 'raw-unreadable-no-host'; Raw = 'not json {'; Exit = 0 }
    @{ Name = 'raw-empty'; Raw = ''; Exit = 0 }
    @{ Name = 'raw-nonascii-host-run-no-data'; Raw = ('{"tool_input":{"command":"echo ' + [char]0xE8 + ' ; dotnet run --project src/' + $hostDll + ' -- serve"}}'); Exit = 2 }
)
foreach ($c in $rawCases) {
    $code = Raw $c.Raw
    $ok = ($code -eq $c.Exit)
    if (-not $ok) { $bad++ }
    Write-Output ('{0} exit={1} want={2} :: {3}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $code, $c.Exit, $c.Name)
}
if ($bad) { Write-Output "SELFTEST FAIL ($bad)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
