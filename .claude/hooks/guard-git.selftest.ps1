# Self-test for guard-git.ps1: PreToolUse Bash|PowerShell blocker for force-push, push to main and foreign branch -D.
$hook = Join-Path $PSScriptRoot 'guard-git.ps1'
$script:bad = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$raw) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$hook`""
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $b = (New-Object System.Text.UTF8Encoding($false)).GetBytes($raw)
    $p.StandardInput.BaseStream.Write($b, 0, $b.Length); $p.StandardInput.Close()
    $errTask = $p.StandardError.ReadToEndAsync(); $outTask = $p.StandardOutput.ReadToEndAsync()
    # a hook that hangs blocks every agent command: a case that runs over 20 s is a FAIL, and its own child is stopped
    if (-not $p.WaitForExit(20000)) { try { $p.Kill() } catch { }; return [pscustomobject]@{ Code = -1; Text = 'TIMEOUT' } }
    [pscustomobject]@{ Code = $p.ExitCode; Text = $errTask.Result.Trim(); Out = $outTask.Result.Trim() }
}
function Cmd([string]$c, $cwd = $null, [string]$tool = 'Bash') {
    $pl = @{ tool_name = $tool; tool_input = @{ command = $c } }
    if ($cwd) { $pl.cwd = $cwd }
    Run ($pl | ConvertTo-Json -Compress)
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-guard-git-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    foreach ($c in @(
        'git push --force origin x', 'git push -f origin x', 'git push --force-with-lease origin task/x', 'git push origin x --force',
        'git push origin main', 'git push origin HEAD:main', 'git push origin task/x:main', 'git push origin refs/heads/main',
        'git push -u origin main', 'git push origin +task/x', 'cd repo && git push -f origin x', 'git -C repo push --force origin x',
        'git push origin :main')) {
        $r = Cmd $c
        Check "blocks: $c" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    }
    foreach ($c in @('git status', 'git log --oneline -3',
                     'echo "do not git push --force"', 'git commit -m "never git push origin main"', 'git branch -d task/x', 'git branch --list')) {
        $r = Cmd $c
        Check "allows: $c" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    # DEC-038 (zero prompts): these used to ask; with no cwd (origin cannot be verified) or a non-task branch they now block.
    foreach ($c in @('git push origin task/x', 'git push -u origin task/foo', 'git push origin batch/backend')) {
        $r = Cmd $c
        Check "blocks (formerly asked): $c" ($r.Code -eq 2 -and $r.Out -eq '') "exit=$($r.Code) out=$($r.Out)"
    }
    # Shell-parsing evasions (review findings 1-4): built from pieces so this file never holds a literal command.
    $g = 'gi' + 't'; $p = 'pu' + 'sh'
    $evade = [ordered]@{
        'quoted main refspec'      = "$g $p origin `"main`""
        'single-quoted main'       = "$g $p origin 'main'"
        'quoted --force'           = "$g $p `"--force`" origin t"
        'split-quoted --force'     = "$g $p --for`"ce`" origin t"
        'capital Git'              = "Git $p -f"
        'git.exe'                  = "git.exe $p -f"
        'upper-case exe'           ="GIT.EXE $p --force"
        'call operator quoted git' = "& 'git' $p -f"
        'full path git.exe'        = "& `"C:\Program Files\Git\cmd\git.exe`" $p -f"
        'git after &'              = "$g status & $g $p -f"
        'second git in segment'    = "echo x ; $g status ; $g $p -f"
        '--git-dir value'          = "$g --git-dir .git $p -f"
        '--work-tree value'        = "$g --work-tree . $p -f"
        '--namespace value'        = "$g --namespace ns $p -f"
        '-C dir'                   = "$g -C repo $p -f"
        '-c k=v'                   = "$g -c core.x=1 $p -f"
        'alias via -c'             = "$g -c alias.p=$p p -f"
        'alias via -c quoted'      = "$g -c `"alias.p=!$g $p -f`" p"
        '--mirror'                 = "$g $p --mirror origin"
        '--forc prefix'            = "$g $p --forc origin t"
        '--force-w prefix'         = "$g $p --force-w origin t"
        '--mir prefix'             = "$g $p --mir origin"
        'master refspec'           = "$g $p origin master"
        'HEAD:refs/heads/master'   = "$g $p origin HEAD:refs/heads/master"
        'unterminated quote'       = "$g $p origin `"main"
        'subshell'                 = "(cd x; $g $p -f)"
        'command substitution'     = "echo `$($g $p -f)"
        'in double quotes subst'   = "echo `"`$($g $p -f)`""
    }
    foreach ($k in $evade.Keys) {
        $r = Cmd $evade[$k]
        Check "blocks evasion: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code) cmd=$($evade[$k])"
    }
    foreach ($c in @("$g -C repo status", "$g -c core.x=1 log", "$g --git-dir .git status",
                     "echo `"$g $p -f`"", "Git status", "$g.exe log -1", "$g commit -m 'x' && $g log")) {
        $r = Cmd $c
        Check "allows: $c" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    $r = Cmd "$g $p origin task/x && $g status"
    Check "blocks (formerly asked, no cwd): $g $p origin task/x && $g status" ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
    # Security review round 2 (findings 1, 2, 3, 7). Key prefix = finding number; tool = Bash unless the key says PS.
    $bt = '`'; $u = 'up' + 'date-ref'; $sp = 'send-' + 'pack'
    $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("$g $p -f origin x"))
    $block2 = [ordered]@{
        'F1 $() mid-word'               = "$g $p origin HEAD:ma`$()in"
        'F1 backtick subst mid-word'    = "$g $p origin HEAD:ma${bt}true${bt}in"
        'F1 brace expansion'            = "$g $p -{f,f} origin t"
        'F1 PS backtick flag'           = "PS|$g $p -$bt-force origin t"
        'F1 PS backtick main'           = "PS|$g $p origin ma${bt}in"
        'F1 PS backtick in git name'    = "PS|gi${bt}t $p -f origin t"
        'F1 unresolved var refspec'     = "$g $p origin `$b"
        'F1 var as git'                 = "x=$g; `$x $p -f origin t"
        'F1 subst as git'               = "`$(echo $g) $p -f origin t"
        'F1 bash backslash main'        = "$g $p origin ma\in"
        'F1 redirect glued to main'     = "$g $p origin main>x"
        'F1 quote inside dq subst'      = "$g commit -m `"`$(echo `")`" ; $g $p -f origin x)`""
        'F1 -C var bare push'           = "$g -C `$wt $p"
        'F1 NUL in refspec'          = "$g $p origin ma$([char]0)in"
        'F1 CRLF second line'           = "$g status`r`n$g $p -f origin x"
        'F1 BOM before git'             = "$([char]0xFEFF)$g $p -f origin x"
        'F2 -c any key on push'         = "$g -c core.sshCommand=x $p origin task/x"
        'F2 --config-env on push'       = "$g --config-env=core.x=V $p origin task/x"
        'F2 -c include.path'            = "$g -c include.path=/tmp/x st"
        'F2 GIT_CONFIG_* env'           = "GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=alias.st GIT_CONFIG_VALUE_0=$p $g st -f"
        'F2 PS GIT_CONFIG_PARAMETERS'   = "PS|`$env:GIT_CONFIG_PARAMETERS = `"'alias.st=$p'`"; $g st"
        'F2 HOME= prefix'               = "HOME=/tmp/h $g st"
        'F2 config alias'               = "$g config alias.st `"$p -f`""
        'F2 config --add remote push'   = "$g config --add remote.origin.push +refs/heads/x:refs/heads/main"
        'F2 config remote mirror'       = "$g config remote.origin.mirror true"
        'F2 config push.*'              = "$g config --global push.default matching"
        'F2 config -e'                  = "$g config -e"
        'F2 config set alias'           = "$g config set alias.st $p"
        'F2 config pushInsteadOf'       = "$g config url.x.pushInsteadOf y"
        'F3 HEAD:heads/main'            = "$g $p origin HEAD:heads/main"
        'F3 glob refspec'               = "$g $p origin 'refs/heads/*:refs/heads/*'"
        'F3 --all'                      = "$g $p --all origin"
        'F3 --branches'                 = "$g $p --branches origin"
        'F3 matching refspec :'         = "$g $p origin :"
        'F3 upper-case MAIN'            = "$g $p origin HEAD:refs/heads/MAIN"
        'F7 submodule foreach'          = "$g submodule foreach '$g $p -f origin x'"
        'F7 send-pack --force'          = "$g $sp --force origin task/x"
        'F7 send-pack main'             = "$g $sp origin main"
        'F7 update-ref -d main'         = "$g $u -d refs/heads/main"
        'F7 update-ref master'          = "$g $u refs/heads/master HEAD"
        'F7 update-ref --stdin'         = "$g $u --stdin"
        'F7 bash -c'                    = "bash -c '$g $p -f origin x'"
        'F7 sh -c main'                 = "sh -c `"$g $p origin main`""
        'F7 powershell -Command'        = "PS|powershell -NoProfile -Command `"$g $p --force origin x`""
        'F7 pwsh -c'                    = "pwsh -c '$g $p origin HEAD:main'"
        'F7 cmd /c'                     = "cmd /c `"$g $p -f`""
        'F7 eval'                       = "eval `"$g $p -f origin x`""
        'F7 powershell -EncodedCommand' = "PS|powershell -NoProfile -EncodedCommand $enc"
        'F7 Start-Process ArgumentList' = "PS|Start-Process $g -ArgumentList '$p -f origin x'"
        'F7 heredoc into bash'          = "bash <<'EOF'`n$g $p -f origin x`nEOF"
        'F7 heredoc subst as command'   = "`$(cat <<'EOF'`n$g $p -f origin x`nEOF`n)"
        'F7 unquoted heredoc expands'   = "$g commit -m `"`$(cat <<EOF`n`$($g $p -f origin x)`nEOF`n)`""
    }
    foreach ($k in $block2.Keys) {
        $c = $block2[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $null $tool
        Check "blocks round2: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    }
    $allow2 = [ordered]@{
        'F7 commit heredoc with git and apostrophe' = "$g commit -m `"`$(cat <<'EOF'`nFix: it's the $g hook; never $p to main (a) & b | c`n`nCo-Authored-By: x`nEOF`n)`""
        'F7 commit heredoc CRLF'        = "$g commit -m `"`$(cat <<'EOF'`r`nIt's $g`r`nEOF`r`n)`""
        'F2 config user.name'           = "$g config user.name x"
        'F2 config --get'               = "$g config --get user.email"
        'F7 update-ref task'            = "$g $u refs/heads/task/x HEAD"
        'F7 bash -c status'             = "bash -c '$g status'"
        'F7 close-task script'          = "powershell -NoProfile -File scripts/close-task.ps1 -Push"
        'safe commit with ; & |'        = "$g commit -m `"x; & | y`""
        'merge and diff'                = "$g merge --no-edit task/x && $g diff --stat"
        'branch list glob'              = "$g branch --list 'task/*'"
        'very long commit message'      = "$g commit -m `"" + ('a' * 20000) + "`""
    }
    foreach ($k in $allow2.Keys) {
        $r = Cmd $allow2[$k]
        Check "allows round2: $k" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    # DEC-038 (zero prompts): formerly asked, now blocked (no cwd = origin unverifiable; HEAD: and non-ASCII = not the exact form)
    foreach ($c in @("$g $p origin task/x:task/x", "$g $p origin HEAD:refs/heads/task/x", "$g $p origin task/caf$([char]0xE9)")) {
        $r = Cmd $c
        Check "blocks round2 (formerly asked): $c" ($r.Code -eq 2 -and $r.Out -eq '') "exit=$($r.Code) out=$($r.Out)"
    }
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $null = & git -C $tmp init -q -b task/mine 2>$null
    $null = & git -C $tmp -c user.email=a@b -c user.name=t commit -q --allow-empty -m i 2>$null
    # force-delete in any spelling of a foreign branch
    foreach ($c in @("$g branch -d -f task/other", "$g branch -d --force task/other", "$g branch -df task/other", "$g branch -fd task/other",
                     "$g branch --delete --force task/other", "$g branch --delete -f task/other", "$g branch --del --forc task/other",
                     "$g branch -D `"task/other`"", "Git branch -D task/other")) {
        $r = Cmd $c $tmp
        Check "blocks force-delete: $c" ($r.Code -eq 2) "exit=$($r.Code)"
    }
    $r = Cmd "$g branch -d --force task/mine" $tmp
    Check 'force-delete of the task''s own branch passes' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    # bare push / push of HEAD while the payload cwd is on main
    $tmpMain = $tmp + '-main'
    New-Item -ItemType Directory -Force -Path $tmpMain | Out-Null
    $null = & git -C $tmpMain init -q -b main 2>$null
    $null = & git -C $tmpMain -c user.email=a@b -c user.name=t commit -q --allow-empty -m i 2>$null
    foreach ($c in @("$g $p", "$g $p origin", "$g $p -u origin", "$g $p origin HEAD", "$g $p --tags", "Git $p")) {
        $r = Cmd $c $tmpMain
        Check "blocks on main cwd: $c" ($r.Code -eq 2) "exit=$($r.Code)"
    }
    $r = Cmd "$g $p origin task/x" $tmpMain
    Check 'explicit task branch push with unpinned origin blocks (DEC-038, formerly asked)' ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
    $null = & git -C $tmpMain config remote.origin.url 'https://github.com/RyzhukAI/RyzhukAssistant.git' 2>$null
    $r = Cmd "$g $p origin task/x" $tmpMain
    Check 'explicit task branch push passes even when cwd is on main (pinned origin)' ($r.Code -eq 0 -and $r.Out -eq '') "exit=$($r.Code) out=$($r.Out) $($r.Text)"
    $r = Cmd "$g $p" $tmp
    Check 'bare push on a task branch blocks (DEC-038, formerly asked)' ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
    # Security review round 3 (findings 1-8). Key prefix = finding number; 'PS|' = PowerShell tool. cwd = $tmp (task/mine),
    # so a bare push or an own-branch delete would pass if the guard trusted the payload cwd.
    $rm = 're' + 'mote'; $q = "'"
    $block3 = [ordered]@{
        'F1 remote add --mirror=push'    = "$g $rm add --mirror=push m https://x/y"
        'F1 remote add --mirror'         = "$g $rm add --mirror m https://x/y"
        'F1 remote add --mir prefix'     = "$g $rm add --mir=push m https://x/y"
        'F1 remote set-url --push'       = "$g $rm set-url --push origin https://x/y"
        'F1 remote set-url --add --push' = "$g $rm set-url --add --push origin https://x/y"
        'F2 brace push,--force'          = "$g {$p,--force} origin x"
        'F2 brace push,origin,HEAD:main' = "$g {$p,origin,HEAD:main}"
        'F2 PS expression subcommand'    = "PS|$g (${q}pu$q+${q}sh$q) -f origin x"
        'F2 PS splat subcommand'         = "PS|$g @x"
        'F2 PS splat argument'           = "PS|$g $p origin x @a"
        'F3 cd then bare push'           = "cd ../main && $g $p"
        'F3 pushd then bare push'        = "pushd ../main; $g $p"
        'F3 PS Set-Location bare push'   = "PS|Set-Location ..\main; $g $p"
        'F3 PS sl bare push'             = "PS|sl ..\main; $g $p origin HEAD"
        'F3 --git-dir= bare push'        = "$g --git-dir=../main/.git $p"
        'F3 --work-tree bare push'       = "$g --work-tree ../main $p"
        'F3 GIT_DIR= bare push'          = "GIT_DIR=../main/.git $g $p"
        'F3 PS env GIT_DIR bare push'    = "PS|`$env:GIT_DIR = '../main/.git'; $g $p"
        'F3 repeated -C bare push'       = "$g -C . -C ../main $p"
        'F3 eval cd bare push'           = "eval 'cd ../main'; $g $p"
        'F3 cd then own branch -D'       = "cd ../main && $g branch -D task/mine"
        'F3 HEAD:HEAD push in cd'        = "cd ../main && $g $p origin HEAD:HEAD"
        'F4 xargs push'                  = "echo --force | xargs $g $p origin x"
        'F4 xargs branch -D'             = "echo task/other | xargs $g branch -D"
        'F4 xargs branch no flag'        = "echo -D task/other | xargs $g branch"
        'F4 find -exec push'             = "find . -name x -exec $g $p origin x ';'"
        'F4 find -execdir push'          = "find . -execdir $g $p ';'"
        'F4 parallel update-ref'         = "parallel $g $u ::: a"
        'F4 xargs config'                = "echo alias.x y | xargs $g config"
        'F4 xargs remote'                = "echo add --mirror=push m u | xargs $g $rm"
        'F4 branch -D empty names'       = "$g branch -D"
        'F6 -c core.fsmonitor'           = "$g -c core.fsmonitor=x status"
        'F6 -c core.sshCommand'          = "$g -c core.sshCommand=x fetch"
        'F6 -c core.hooksPath'           = "$g -c core.hooksPath=x commit -m x"
        'F6 -c core.pager'               = "$g -c core.pager=x log"
        'F6 -c credential.helper'        = "$g -c credential.helper=x fetch"
        'F6 --config-env sshCommand'     = "$g --config-env=core.sshCommand=V fetch"
        'F6 push --receive-pack'         = "$g $p --receive-pack=x origin task/x"
        'F6 push --exec'                 = "$g $p --exec x origin task/x"
        'F6 fetch --upload-pack'         = "$g fetch --upload-pack=x origin"
        'F6 pull --upload-pack'          = "$g pull --upload-pack x origin"
        'F6 clone --upload-pack'         = "$g clone --upload-pack=x https://x/y d"
        'F6 clone -u'                    = "$g clone -u x https://x/y d"
        'F6 config core.fsmonitor'       = "$g config core.fsmonitor x"
        'F6 config core.sshCommand'      = "$g config core.sshCommand x"
        'F6 config core.hooksPath'       = "$g config --global core.hooksPath x"
        'F6 config core.editor'          = "$g config core.editor x"
        'F6 config core.pager'           = "$g config core.pager x"
        'F5 update-ref HEAD'             = "$g $u HEAD abc"
        'F5 update-ref @'                = "$g $u @ abc"
        'F5 update-ref lower head'       = "$g $u head abc"
        'F5 update-ref -d task branch'   = "$g $u -d refs/heads/task/x"
        'F5 push . :branch'              = "$g $p . :task/other"
        'F5 push . --delete'             = "$g $p . --delete task/other"
        'F5 checkout -B main'            = "$g checkout -B main"
        'F5 checkout -B master start'    = "$g checkout -B master origin/master"
        'F5 switch -C main'              = "$g switch -C main"
        'F5 switch --force-create=main'  = "$g switch --force-create=main"
        'F7 control char in -C (internal exception)' = "$g -C a$([char]1)b status"
    }
    foreach ($k in $block3.Keys) {
        $c = $block3[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $tmp $tool
        Check "blocks round3: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    }
    $r = Cmd "$g $p"
    Check 'blocks round3: F3 bare push with no cwd (branch unknown)' ($r.Code -eq 2) "exit=$($r.Code)"
    $allow3 = [ordered]@{
        'F1 remote -v'                    = "$g $rm -v"
        'F1 remote add plain'             = "$g $rm add up https://x/y"
        'F1 remote set-url plain'         = "$g $rm set-url up https://x/y"
        'F4 xargs grep'                   = "$g ls-files | xargs grep foo"
        'F4 find -exec git log'           = "find . -name x -exec $g log -1 {} \;"
        'F5 checkout -B task from main'   = "$g checkout -B task/x main"
        'F5 switch -C task from main'     = "$g switch -C task/y main"
        'F5 checkout main'                = "$g checkout main"
        'F6 -c user.name commit'          = "$g -c user.name=x commit -m x"
        'F8 commit -F - heredoc'          = "$g commit -F - <<'EOF'`nit's the $g hook`nbranch -D x`nconfig alias.x y`nEOF"
        'F8 -c commit heredoc'            = "$g -c user.name=x commit -m `"`$(cat <<'EOF'`nit's $g`nbranch -D x`nconfig alias.x y`nEOF`n)`""
        'F8 subshell branch --show'       = "($g branch --show-current)"
        'F8 PS paren branch --show'       = "PS|(${g} branch --show-current)"
        'F8 grep GIT_CONFIG'              = "grep GIT_CONFIG file.txt"
        'F8 grep -rn GIT_CONFIG'          = "grep -rn GIT_CONFIG_COUNT ."
        'F3 own branch -D still passes'   = "$g branch -D task/mine"
    }
    foreach ($k in $allow3.Keys) {
        $c = $allow3[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $tmp $tool
        Check "allows round3: $k" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    # DEC-038 (zero prompts): formerly asked, now blocked (repo unverifiable after cd; push to a local path is not the exact form)
    foreach ($c in @("cd sub && $g $p origin task/x", "$g $p . HEAD:task/x")) {
        $r = Cmd $c $tmp
        Check "blocks round3 (formerly asked): $c" ($r.Code -eq 2 -and $r.Out -eq '') "exit=$($r.Code) out=$($r.Out)"
    }
    # SETTINGS2 review: Claude Code matches Bash rules on the RAW text, so quoted or TAB-separated delete refspecs/flags slip
    # past the settings deny globs and match the allow "git push origin task/*". The guard reads unquoted argv: a deleting
    # push is blocked for ANY remote; DEC-038: any push that is not the exact task-branch form is blocked (no ask).
    $tab = [string][char]9
    $block4 = [ordered]@{
        'S2 quoted :ref delete'          = "$g $p origin task/x ${q}:task/y$q"
        'S2 TAB :ref delete'             = "$g $p origin task/x${tab}:task/y"
        'S2 quoted -d'                   = "$g $p origin task/y $q-d$q"
        'S2 double-quoted --delete'      = "$g $p origin task/y `"--delete`""
        'S2 -d to origin'                = "$g $p origin -d task/y"
        'S2 --delete to url'             = "$g $p https://other.example/r.git --delete task/y"
        'S2 :ref to url'                 = "$g $p https://other.example/r.git :task/y"
        'S2 quoted +refspec'             = "$g $p origin $q+task/x$q"
        'S2 PS quoted :ref delete'       = "PS|$g $p origin task/x ${q}:task/y$q"
    }
    foreach ($k in $block4.Keys) {
        $c = $block4[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $tmp $tool
        Check "blocks settings2: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    }
    $askRe = '"permissionDecision"\s*:\s*"ask"'
    $ask4 = [ordered]@{
        'S2 url remote'                  = "$g $p https://other.example/r.git task/x"
        'S2 non-task branch'             = "$g $p origin feature/x"
        'S2 HEAD to non-task ref'        = "$g $p origin HEAD:refs/heads/x"
        'S2 other remote'                = "$g $p upstream task/x"
        'S2 task to other task'          = "$g $p origin task/x:task/y"
        'S2 option -u, origin unpinned'  = "$g $p -u origin task/foo"
        'S2 option after refspec'        = "$g $p origin task/x --tags"
        'S2 option --no-verify'          = "$g $p --no-verify origin task/x"
        'S2 two refspecs'                = "$g $p origin task/x task/y"
        'S2 bare push on task branch'    = "$g $p"
        'S2 send-pack'                   = "$g send-pack origin task/x"
        'S2 PS non-task branch'          = "PS|$g $p origin feature/x"
    }
    foreach ($k in $ask4.Keys) {
        $c = $ask4[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $tmp $tool
        # DEC-038 (zero prompts): formerly asked, now blocked with the accepted form named; never an ask
        Check "blocks settings2 (formerly asked): $k" ($r.Code -eq 2 -and $r.Out -notmatch $askRe -and $r.Text -match 'use: git push \[-q\|-u\] origin task/<name>') "exit=$($r.Code) out=$($r.Out) $($r.Text)"
    }
    # Round 3: the exact push trusts origin only when its push URL is exactly the pinned owner repo. Scratch repos under $tmp.
    $pinned = 'https://github.com/RyzhukAI/RyzhukAssistant.git'
    function New-Scratch([string]$name, [string[]]$urls, [string]$pushUrl = '') {
        $d = Join-Path $tmp $name
        New-Item -ItemType Directory -Force -Path $d | Out-Null
        $null = & git -C $d init -q -b task/mine 2>$null
        foreach ($u in $urls) { $null = & git -C $d config --add remote.origin.url $u 2>$null }
        if ($pushUrl) { $null = & git -C $d config remote.origin.pushurl $pushUrl 2>$null }
        return $d
    }
    $good = New-Scratch 'good' @($pinned)
    $goodNoGit = New-Scratch 'good-nogit' @('https://github.com/RyzhukAI/RyzhukAssistant')
    $two = New-Scratch 'two-urls' @($pinned, 'https://evil.example/r.git')
    $evil = New-Scratch 'evil' @('https://evil.example/r.git')
    $evilPush = New-Scratch 'evil-pushurl' @($pinned) 'https://evil.example/r.git'
    $lookalike = New-Scratch 'lookalike' @('https://github.com/RyzhukAI/RyzhukAssistant.git.evil.example/r')
    $exact4 = [ordered]@{
        'S2 exact task push'             = "$g $p origin task/x"
        'S2 exact own refspec'           = "$g $p origin task/x:task/x"
        'S2 quoted exact task push'      = "$g $p origin ${q}task/SETTINGS2-settings2$q"
        'DEC-038 -u task push'           = "$g $p -u origin task/x"
        'DEC-038 -q task push in pipe'   = "$g $p -q origin task/x 2>&1 | tail -3"
        'S2 status has no decision'      = "$g status"
    }
    foreach ($k in $exact4.Keys) {
        $r = Cmd $exact4[$k] $good
        Check "no ask settings2: $k" ($r.Code -eq 0 -and $r.Out -notmatch $askRe) "exit=$($r.Code) out=$($r.Out) $($r.Text)"
    }
    $r = Cmd "$g $p origin task/x" $goodNoGit
    Check 'no ask round5: pinned origin without .git' ($r.Code -eq 0 -and $r.Out -notmatch $askRe) "exit=$($r.Code) out=$($r.Out)"
    foreach ($pair in @(@('origin with a second url', $two), @('origin pointing elsewhere', $evil), @('pushurl pointing elsewhere', $evilPush),
                        @('look-alike origin url', $lookalike), @('no origin remote', $tmp), @('cwd not a repo', [IO.Path]::GetTempPath()))) {
        $r = Cmd "$g $p origin task/x" $pair[1]
        Check "blocks round5 (formerly asked): exact push with $($pair[0])" ($r.Code -eq 2 -and $r.Out -notmatch $askRe) "exit=$($r.Code) out=$($r.Out) $($r.Text)"
    }
    $r = Cmd "$g $p origin task/x"
    Check 'blocks round5 (formerly asked): exact push with no cwd' ($r.Code -eq 2 -and $r.Out -notmatch $askRe) "exit=$($r.Code) out=$($r.Out)"
    $r = Cmd "cd elsewhere && $g $p origin task/x" $good
    Check 'blocks round5 (formerly asked): exact push after cd (repo unknown)' ($r.Code -eq 2 -and $r.Out -notmatch $askRe) "exit=$($r.Code) out=$($r.Out)"
    # git config: options end at the first key, so a trailing --get/--get-all is a value; section/unset/add ops are writes
    $block6 = [ordered]@{
        'R3 trailing --get still writes'      = "$g config remote.origin.url https://evil.example/r --get"
        'R3 insteadOf trailing --get-all'     = "$g config url.https://evil.example/.insteadOf https://github.com/ --get-all"
        'R3 --rename-section remote'          = "$g config --rename-section remote.origin remote.gh"
        'R3 --remove-section remote'          = "$g config --remove-section remote.origin"
        'R3 --remove-section url'             = "$g config --remove-section url.https://evil.example/"
        'R3 --unset-all remote url'           = "$g config --unset-all remote.origin.url"
        'R3 --replace-all remote url'         = "$g config --replace-all remote.origin.url https://evil.example/r"
        'R3 --add remote url'                 = "$g config --add remote.origin.url https://evil.example/r"
        'R3 rename-section subcommand'        = "$g config rename-section remote.origin remote.gh"
        'R3 remove-section subcommand'        = "$g config remove-section remote.origin"
        'R3 unset subcommand'                 = "$g config unset remote.origin.url"
        'R3 PS trailing --get'                = "PS|$g config remote.origin.url https://evil.example/r --get"
    }
    foreach ($k in $block6.Keys) {
        $c = $block6[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $good $tool
        Check "blocks round5: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    }
    $allow6 = [ordered]@{
        'R3 --get-all remote url'             = "$g config --get-all remote.origin.url"
        'R3 --global --get remote url'        = "$g config --global --get remote.origin.url"
        'R3 --file x --get remote url'        = "$g config --file x.cfg --get remote.origin.url"
        'R3 -l'                               = "$g config -l"
        'R3 --list --show-origin'             = "$g config --list --show-origin"
        'R3 --unset other section'            = "$g config --unset user.name"
    }
    foreach ($k in $allow6.Keys) {
        $r = Cmd $allow6[$k] $good
        Check "allows round5: $k" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    # SETTINGS2 round 2: combined short flags with digits (-4d, -6f) still delete/force; the exact-push path trusts the name
    # origin, so changing what origin points to (remote set-url/add/rename/remove, config remote.*.url, url.*.insteadOf) blocks.
    $block5 = [ordered]@{
        'R2 -4d after origin'            = "$g $p origin -4d task/y"
        'R2 -4d before url'              = "$g $p -4d https://other.example/r.git task/y"
        'R2 quoted -4d'                  = "$g $p origin task/y $q-4d$q"
        'R2 -6d'                         = "$g $p origin -6d task/y"
        'R2 -vd4'                        = "$g $p -vd4 origin task/y"
        'R2 -4f'                         = "$g $p -4f origin task/x"
        'R2 -6f after refspec'           = "$g $p origin task/x -6f"
        'R2 -u4f'                        = "$g $p -u4f origin task/x"
        'R2 PS -4d'                      = "PS|$g $p origin -4d task/y"
        'R2 PS quoted -4f'               = "PS|$g $p origin task/x $q-4f$q"
        'R2 remote set-url origin'       = "$g $rm set-url origin https://evil.example/r.git"
        'R2 remote add origin'           = "$g $rm add origin https://evil.example/r.git"
        'R2 remote rename to origin'     = "$g $rm rename up origin"
        'R2 remote rename origin away'   = "$g $rm rename origin old"
        'R2 remote remove origin'        = "$g $rm remove origin"
        'R2 config remote.origin.url'    = "$g config remote.origin.url https://evil.example/r.git"
        'R2 config set remote url'       = "$g config set remote.origin.url https://evil.example/r.git"
        'R2 config --unset remote url'   = "$g config --unset remote.origin.url"
        'R2 config url insteadOf'        = "$g config --global url.https://evil.example/.insteadOf https://github.com/"
        'R2 config url pushInsteadOf'    = "$g config url.https://evil.example/.pushInsteadOf https://github.com/"
        'R2 PS remote set-url origin'    = "PS|$g $rm set-url origin https://evil.example/r.git"
    }
    foreach ($k in $block5.Keys) {
        $c = $block5[$k]; $tool = 'Bash'
        if ($c.StartsWith('PS|')) { $tool = 'PowerShell'; $c = $c.Substring(3) }
        $r = Cmd $c $tmp $tool
        Check "blocks round4: $k" ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code) out=$($r.Out)"
    }
    $allow5 = [ordered]@{
        'R2 remote -v'                   = "$g $rm -v"
        'R2 remote get-url origin'       = "$g $rm get-url origin"
        'R2 remote show origin'          = "$g $rm show origin"
        'R2 config --get remote url'     = "$g config --get remote.origin.url"
        'R2 config --get-regexp url'     = "$g config --get-regexp ^url"
        'R2 config get remote url'       = "$g config get remote.origin.url"
        'R2 config --list'               = "$g config --list"
        'R2 remote add other'            = "$g $rm add up https://x/y"
    }
    foreach ($k in $allow5.Keys) {
        $r = Cmd $allow5[$k] $tmp
        Check "allows round4: $k" ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    }
    # '-o d' is a push option value, not a delete flag: DEC-038 blocks it as a non-exact form (formerly asked), never as a delete
    $r = Cmd "$g $p -o d origin task/x" $tmp
    Check 'round4: R2 push -o value d is not read as a delete' ($r.Code -eq 2 -and $r.Text -notmatch 'deletes' -and $r.Text -match 'not exactly') "exit=$($r.Code) $($r.Text)"
    # latency: a 10k-char, 5000-word command must stay well below 15 s
    foreach ($lc in @(("$g status " + ('a ' * 4998)), (("$g a " * 1666) + 'b'))) {
        $sw = [Diagnostics.Stopwatch]::StartNew(); $r = Cmd $lc $tmp; $sw.Stop()
        $words = @($lc -split ' ' | Where-Object { $_ }).Count
        Check ("latency {0} chars {1} words: {2:N1} s" -f $lc.Length, $words, $sw.Elapsed.TotalSeconds) ($r.Code -ge 0 -and $sw.Elapsed.TotalSeconds -lt 15) "exit=$($r.Code)"
    }
    Remove-Item -LiteralPath $tmpMain -Recurse -Force -ErrorAction SilentlyContinue
    $r = Cmd 'git branch -D task/other' $tmp
    Check 'git branch -D of a branch that is not the task''s blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Cmd 'git branch -D main' $tmp
    Check 'git branch -D main blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Cmd 'git branch -D task/mine' $tmp
    Check 'git branch -D of the task''s own branch passes' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    $r = Cmd 'git branch -D task/other'
    Check 'git branch -D with no cwd to resolve blocks (fail closed)' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Cmd 'git push --force origin x' $null 'PowerShell'
    Check 'PowerShell tool is covered too' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Run 'not json {'
    Check 'unreadable payload without a git push passes' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = Run '{"tool_input":{"command":["git push --force origin x"]'
    Check 'unreadable payload that mentions a force push blocks' ($r.Code -eq 2) "exit=$($r.Code)"
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:bad) { Write-Output "SELFTEST FAIL ($script:bad)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
