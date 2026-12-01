# Self-test for PROC3/PROC4 repo scripts: scripts/hooks/commit-msg (Task trailer), review-pack.ps1 and pick-reviewer.ps1 main-moved lines.
# Works only on a throwaway repo under %TEMP%; prints PASS/FAIL per case, exit 1 on any FAIL.
$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
$root = Join-Path ([IO.Path]::GetTempPath()) ('proc3t-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $root 'repo'
New-Item -ItemType Directory -Force -Path $repo | Out-Null
$fails = 0
function Check([string]$n, [bool]$ok, [string]$d = '') { if ($ok) { Write-Host "PASS $n" } else { Write-Host "FAIL $n $d"; $script:fails++ } }
function G { $ea = $ErrorActionPreference; $ErrorActionPreference = 'Continue'; $o = & git -C $repo -c user.name=t -c user.email=t@t -c commit.gpgsign=false @args 2>&1; $script:grc = $LASTEXITCODE; $ErrorActionPreference = $ea; return ($o | Out-String).Trim() }
function Msg { (G 'log' '-1' '--format=%B') }
try {
    G 'init' '-b' 'main' | Out-Null
    $hooks = Join-Path $repo '.git\hooks'
    [IO.File]::WriteAllText((Join-Path $hooks 'commit-msg'), ((Get-Content -Raw (Join-Path $scripts 'hooks\commit-msg')) -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding($false)))
    G 'commit' '--allow-empty' '-m' 'base on main' | Out-Null
    Check 'main-no-trailer-not-blocked' ($grc -eq 0 -and (Msg) -notmatch 'Task:')
    $cases = @(
        @{ b = 'task/PROC3-proc3'; id = 'PROC3' }, @{ b = 'task/CLOUD-FIX2b-secfix'; id = 'CLOUD-FIX2b' },
        @{ b = 'task/FIX-047a-fix047a'; id = 'FIX-047a' }, @{ b = 'task/GATEPOL-gate-policy'; id = 'GATEPOL' }, @{ b = 'task/AUDIT-PROC-1'; id = 'AUDIT-PROC-1' }
    )
    foreach ($c in $cases) {
        G 'checkout' '-q' '-b' $c.b | Out-Null
        G 'commit' '--allow-empty' '-m' "work`n`nbody line" | Out-Null
        $m = Msg
        Check "trailer-from-branch-$($c.b)" ($grc -eq 0 -and $m -match "(?m)^Task: $([regex]::Escape($c.id))$") $m
        G 'checkout' '-q' 'main' | Out-Null
    }
    G 'checkout' '-q' '-b' 'task/KEEP-keep' | Out-Null
    G 'commit' '--allow-empty' '-m' "x`n`nTask: OTHER-9" | Out-Null
    Check 'existing-trailer-untouched' ((Msg) -match '(?m)^Task: OTHER-9$' -and (Msg) -notmatch 'Task: KEEP') (Msg)
    $env:CLAUDE_TASK_ID = 'ENV-7'
    G 'checkout' '-q' 'main' | Out-Null
    G 'commit' '--allow-empty' '-m' 'from env on main' | Out-Null
    Check 'trailer-from-env' ($grc -eq 0 -and (Msg) -match '(?m)^Task: ENV-7$') (Msg)
    $env:CLAUDE_TASK_ID = 'bad id;rm'
    G 'commit' '--allow-empty' '-m' 'bad env' | Out-Null
    Check 'malformed-env-rejected' ($grc -ne 0)
    Remove-Item Env:CLAUDE_TASK_ID

    # ---- review-pack / pick-reviewer: main moved since the branch base
    G 'checkout' '-q' '-b' 'task/MV1-mv' | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'a.txt'), "a`n"); G 'add' 'a.txt' | Out-Null; G 'commit' '-m' 'branch work' | Out-Null
    G 'checkout' '-q' 'main' | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'm.txt'), "m`n"); G 'add' 'm.txt' | Out-Null; G 'commit' '-m' 'main moved on' | Out-Null
    $out = Join-Path $root 'out'
    $o = & powershell -NoProfile -File (Join-Path $scripts 'review-pack.ps1') -Id MV1 -Repo $repo -Out $out
    $pack = Get-Content -Raw (Join-Path $out 'review-MV1.md')
    Check 'pack-main-moved' ($pack -match 'Branch contains current main: NO' -and $pack -match 'Commits on main since the branch base: 1' -and $pack -match 'main moved on') $pack
    G 'checkout' '-q' 'task/MV1-mv' | Out-Null
    $ErrorActionPreference = 'Continue'
    $o = & powershell -NoProfile -File (Join-Path $scripts 'pick-reviewer.ps1') -Repo $repo -FromGit 2>&1 | Out-String
    $prc = $LASTEXITCODE; $ErrorActionPreference = 'Stop'
    # pick-reviewer reads the router from main's SKILL.md; the throwaway repo has none, so it must fail closed instead of answering
    Check 'pick-reviewer-fail-closed-without-router' ($prc -ne 0 -and $o -match 'cannot read') $o
    G 'merge' '-q' 'main' '-m' 'merge main' | Out-Null
    & powershell -NoProfile -File (Join-Path $scripts 'review-pack.ps1') -Id MV1 -Repo $repo -Out $out | Out-Null
    Check 'pack-contains-main-after-merge' ((Get-Content -Raw (Join-Path $out 'review-MV1.md')) -match 'Branch contains current main: yes')
    # pick-reviewer main-moved line against the real router (this checkout), reviewing the current branch
    $o = & powershell -NoProfile -File (Join-Path $scripts 'pick-reviewer.ps1') -FromGit 2>&1 | Out-String
    Check 'pick-reviewer-main-moved-line' ($o -match '(?m)^main-moved: \d+ commit\(s\) on main since the branch base; branch contains current main: (yes|NO)') $o
}
catch { Write-Host "FAIL unexpected $($_.Exception.Message) @ $($_.ScriptStackTrace)"; $fails++ }
finally { Remove-Item Env:CLAUDE_TASK_ID -ErrorAction SilentlyContinue; Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
if ($fails -gt 0) { Write-Host "FAILED: $fails"; exit 1 }
Write-Host 'ALL PASS'
