<#
.SYNOPSIS
  Self-test of scripts/cloud-merge.ps1 on THROWAWAY repos under %TEMP% (a fake bare origin, a work clone in a
  non-ASCII path, fake task/CLOUD-T* branches, stub verify/gitleaks scripts). Never touches the real repo, its origin or
  other worktrees. The real gitleaks binary is used only against the throwaway repo. Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$cm = Join-Path (Split-Path $PSScriptRoot -Parent) 'cloud-merge.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-cloudmerge-{0}-{1}" -f [string][char]0x00E9, [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$env:GIT_TERMINAL_PROMPT = '0'

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir -c user.name=t -c user.email=t@t -c commit.gpgsign=false @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    if ($code -ne 0) { throw "git $($a -join ' ') failed: $($o -join ' / ')" }
    return $o
}
function Head([string]$dir, [string]$ref = 'HEAD') { return (G $dir @('rev-parse', $ref) | Select-Object -First 1) }
function WriteFile([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false))) }
function Cm([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $cm @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
# SYNC3: the script now PUBLISHES (publish/main-<sha12> + PR) instead of pushing main. A real PR merge is simulated by the harness AFTER the
# run: origin main is fast-forwarded to the publish branch, which is deleted, and the work clone fetches. What the script left on origin before
# that is kept in $script:lastPub / $script:mainBefore, so the cases can still assert "origin main untouched, publish branch at the tip".
$script:lastPub = @(); $script:mainBefore = ''
function RunRaw([string[]]$a) { return Cm (@('-RepoPath', $work, '-VerifyScript', $stubVerify, '-GitleaksCmd', $stubLeaks) + $a) }
function SimMerge {
    $script:mainBefore = Head $origin 'main'
    $script:lastPub = @(G $origin @('for-each-ref', '--format=%(refname) %(objectname)', 'refs/heads/publish') | Where-Object { $_ })
    foreach ($l in $script:lastPub) {
        $f = $l -split ' '
        $ff = $true; try { G $origin @('merge-base', '--is-ancestor', (Head $origin 'main'), $f[1]) | Out-Null } catch { $ff = $false }
        if ($ff) { G $origin @('update-ref', 'refs/heads/main', $f[1]) | Out-Null }
        G $origin @('update-ref', '-d', $f[0]) | Out-Null
    }
    G $work @('fetch', '-q', 'origin', '--prune') | Out-Null
}
function Run([string[]]$a) { $r = RunRaw $a; SimMerge; return $r }
# the real gh must never be reached: PATH entries holding a gh outside the throwaway root are dropped
function NoGh([string]$path) {
    return ((($path -split ';') | Where-Object { $_ -and ($_.StartsWith($tmp, [StringComparison]::OrdinalIgnoreCase) -or -not ((Test-Path -LiteralPath (Join-Path $_ 'gh.exe') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.cmd') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.bat') -ErrorAction SilentlyContinue))) }) -join ';')
}
function PubAtHead { return (@($script:lastPub | Where-Object { $_ -match ('\Arefs/heads/publish/main-' + (Head $work 'main').Substring(0, 12) + ' ' + (Head $work 'main') + '\z') }).Count -eq 1) }
# Adds a branch task/CLOUD-<id> on origin (via the seed clone) with one file change; returns nothing.
function NewBranch([string]$id, [string]$file, [string]$content) {
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    G $seed @('checkout', '-q', '-b', "task/CLOUD-$id") | Out-Null
    WriteFile (Join-Path $seed $file) $content
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', "cloud $id") | Out-Null
    G $seed @('push', '-q', 'origin', "task/CLOUD-$id") | Out-Null
    G $seed @('checkout', '-q', 'main') | Out-Null
}
function OriginHas([string]$branch) { return (@(G $seed @('ls-remote', '--heads', 'origin', $branch)).Count -gt 0 -and (G $seed @('ls-remote', '--heads', 'origin', $branch) | Select-Object -First 1) -ne '') }

try {
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $origin = Join-Path $tmp 'origin.git'
    $seed = Join-Path $tmp 'seed'
    $work = Join-Path $tmp ("work {0}" -f [string][char]0x00FC)
    $stubVerify = Join-Path $tmp 'stub-verify.ps1'
    $stubLeaks = Join-Path $tmp 'stub-gitleaks.ps1'
    $vlog = Join-Path $tmp 'verify.log'
    # stubs are written WITH a BOM: Windows PowerShell 5.1 reads BOM-less files as ANSI and would mangle the non-ASCII log path
    $bom = New-Object Text.UTF8Encoding($true)
    # STUB_TOUCH: append to that file (an owner edit made during the gate). STUB_BUMP_DIR/STUB_BUMP_BRANCH: push one more commit to that
    # branch of origin (a cloud push landing after the fetch).
    $stubLines = @(
        'param([Parameter(ValueFromRemainingArguments=$true)]$a)',
        '$ErrorActionPreference = ''Stop''',
        ('Add-Content -LiteralPath ''' + $vlog + ''' -Value ($a -join '' '')'),
        'if ($env:STUB_LOCKFILE) { $lk = Test-Path -LiteralPath $env:STUB_LOCKFILE; $lp = ''''; if ($lk) { $lp = ([IO.File]::ReadAllText($env:STUB_LOCKFILE)).Trim() }; Add-Content -LiteralPath $env:STUB_LOCKLOG -Value (''lock='' + $lk + '' pid='' + $lp) }',
        'if ($env:STUB_TOUCH) { Add-Content -LiteralPath $env:STUB_TOUCH -Value ''owner edit'' }',
        'if ($env:STUB_BUMP_DIR) {',
        '    $d = $env:STUB_BUMP_DIR; $b = $env:STUB_BUMP_BRANCH; $g = @(''-C'', $d, ''-c'', ''user.name=t'', ''-c'', ''user.email=t@t'', ''-c'', ''commit.gpgsign=false'')',
        '    $ErrorActionPreference = ''Continue''',
        '    & git @g checkout -q $b 2>&1 | Out-Null',
        '    Set-Content -LiteralPath (Join-Path $d ''bump.txt'') -Value ([Guid]::NewGuid().ToString())',
        '    & git @g add -A 2>&1 | Out-Null',
        '    & git @g commit -q -m bump 2>&1 | Out-Null',
        '    & git @g push -q origin $b 2>&1 | Out-Null',
        '    & git @g checkout -q main 2>&1 | Out-Null',
        '    $ErrorActionPreference = ''Stop''',
        '}',
        'if ($env:STUB_VERIFY_EXIT) { exit [int]$env:STUB_VERIFY_EXIT }',
        'exit 0')
    [IO.File]::WriteAllText($stubVerify, (($stubLines -join "`r`n") + "`r`n"), $bom)
    [IO.File]::WriteAllText($stubLeaks, ('param([Parameter(ValueFromRemainingArguments=$true)]$a)' + "`r`n" + 'if ($env:STUB_LEAK_EXIT) { exit [int]$env:STUB_LEAK_EXIT }' + "`r`n" + 'exit 0'), $bom)

    G $tmp @('init', '-q', '--bare', '-b', 'main', $origin) | Out-Null
    G $tmp @('clone', '-q', $origin, $seed) | Out-Null
    WriteFile (Join-Path $seed 'base.txt') "line1`nline2`nline3`n"
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'base') | Out-Null
    G $seed @('branch', '-M', 'main') | Out-Null
    G $seed @('push', '-q', 'origin', 'main') | Out-Null
    G $tmp @('clone', '-q', $origin, $work) | Out-Null
    G $work @('config', 'user.name', 't') | Out-Null
    G $work @('config', 'user.email', 't@t') | Out-Null
    G $work @('config', 'commit.gpgsign', 'false') | Out-Null
    # SYNC3: the publish helper needs a GitHub URL in remote.origin.url; insteadOf makes git talk to the local bare repo
    G $work @('remote', 'set-url', 'origin', 'https://github.com/selftest/repo.git') | Out-Null
    G $work @('config', ('url.' + ($origin -replace '\\', '/') + '.insteadOf'), 'https://github.com/selftest/repo.git') | Out-Null
    $env:PATH = NoGh $env:PATH
    NewBranch 'T1' 't1.txt' "t1`n"

    # --- clean merge + push (non-ASCII work path, stubs)
    $r = Run @('-Branch', 'task/CLOUD-T1')
    Check 'clean merge: exit 0 and MERGED/GATE ok/LEAKS none/PUBLISHED pr lines' ($r.Code -eq 0 -and $r.Text -match 'MERGED [0-9a-f]{7}' -and $r.Text -match 'GATE ok' -and $r.Text -match 'LEAKS none' -and $r.Text -match 'PUBLISHED pr [0-9a-f]{7}' -and $r.Text -notmatch 'PUSHED') $r.Text
    Check 'clean merge: published through a PR branch at the merge commit, origin main untouched until the PR merges (never a direct push)' ((PubAtHead) -and $script:mainBefore -ne (Head $work 'main') -and $r.Text -match 'PR NEEDED https://github.com/selftest/repo/compare/main\.\.\.publish/main-') "pub=$($script:lastPub -join ',') $($r.Text)"
    Check 'clean merge: after the (simulated) PR merge origin main == local main and t1.txt present' ((Head $work 'main') -eq (Head $origin 'main') -and (Test-Path -LiteralPath (Join-Path $work 't1.txt'))) ''
    Check 'clean merge: --no-ff merge commit (two parents)' (@((G $work @('rev-list', '--parents', '-n', '1', 'HEAD') | Select-Object -First 1) -split ' ').Count -eq 3) ''
    $vl = @(Get-Content -LiteralPath $vlog)
    Check 'clean merge: verify ran build then fast -NoRestore' ($vl.Count -eq 2 -and $vl[0] -eq '-Stage build' -and $vl[1] -eq '-Stage fast -NoRestore') ($vl -join ' | ')
    Check 'clean merge: branch kept without -DeleteBranch' ((OriginHas 'task/CLOUD-T1')) ''

    # --- replay / duplicate
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-T1')
    Check 'replay of an already merged branch: exit 0, ALREADY MERGED, HEAD unchanged' ($r.Code -eq 0 -and $r.Text -match 'ALREADY MERGED' -and (Head $work) -eq $before) $r.Text

    # --- -DeleteBranch only after push
    NewBranch 'T4' 't4.txt' "t4`n"
    $r = Run @('-Branch', 'task/CLOUD-T4', '-DeleteBranch')
    Check 'merge with -DeleteBranch: exit 0 and DELETED, origin branch gone' ($r.Code -eq 0 -and $r.Text -match 'DELETED origin/task/CLOUD-T4' -and -not (OriginHas 'task/CLOUD-T4')) $r.Text
    NewBranch 'T5' 't5.txt' "t5`n"
    $env:STUB_LEAK_EXIT = '1'
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-T5', '-DeleteBranch')
    Check 'leaks found: exit 1, merge undone, nothing pushed, origin branch kept' ($r.Code -eq 1 -and $r.Text -match 'LEAKS found' -and $r.Text -match 'UNDONE' -and (Head $work) -eq $before -and (Head $origin 'main') -eq $before -and (OriginHas 'task/CLOUD-T5')) $r.Text
    $env:STUB_LEAK_EXIT = $null
    $env:STUB_VERIFY_EXIT = '1'
    $r = Run @('-Branch', 'task/CLOUD-T5', '-DeleteBranch')
    Check 'gate failure: exit 1, GATE FAIL, merge undone, not pushed, branch kept' ($r.Code -eq 1 -and $r.Text -match 'GATE FAIL' -and $r.Text -match 'UNDONE' -and (Head $work) -eq $before -and (Head $origin 'main') -eq $before -and (OriginHas 'task/CLOUD-T5')) $r.Text
    $env:STUB_VERIFY_EXIT = $null
    $cmLock = Join-Path $work '.git/ryzhuk-close-task.lock'
    Check 'GATE3 lock: released after a leak refusal and after a gate failure (no stale lock left)' (-not (Test-Path -LiteralPath $cmLock)) ''

    # --- GATE3 review fix: the merge phase holds the shared close-task lock (the idle gate bot skips while it is held)
    $lockLog = Join-Path $tmp 'lock.log'
    $env:STUB_LOCKFILE = $cmLock
    $env:STUB_LOCKLOG = $lockLog
    $r = Run @('-Branch', 'task/CLOUD-T5')
    $env:STUB_LOCKFILE = $null
    $env:STUB_LOCKLOG = $null
    $ll = @(Get-Content -LiteralPath $lockLog)
    Check 'GATE3 lock: held (with a numeric pid) during both verify stages, released after a clean merge+push, exit 0' ($r.Code -eq 0 -and $ll.Count -eq 2 -and (@($ll | Where-Object { $_ -match '^lock=True pid=\d+$' }).Count -eq 2) -and -not (Test-Path -LiteralPath $cmLock)) "code=$($r.Code) $($ll -join '|') $($r.Text)"
    NewBranch 'TL1' 'tl1.txt' "tl1`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    [IO.File]::WriteAllText($cmLock, [string]$PID, [Text.Encoding]::ASCII)
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-TL1')
    Check 'GATE3 lock: a live close-task/cloud-merge pid holds the lock -> exit 2 REFUSE, nothing merged, the foreign lock is left alone' ($r.Code -eq 2 -and $r.Text -match 'REFUSE another close-task or cloud-merge run' -and (Head $work) -eq $before -and (Test-Path -LiteralPath $cmLock) -and ([IO.File]::ReadAllText($cmLock)) -eq [string]$PID) $r.Text
    [IO.File]::WriteAllText($cmLock, 'not a pid', [Text.Encoding]::ASCII)
    $r = Run @('-Branch', 'task/CLOUD-TL1')
    Check 'GATE3 lock: an unreadable fresh lock fails closed (exit 2, nothing merged)' ($r.Code -eq 2 -and (Head $work) -eq $before -and (Test-Path -LiteralPath $cmLock)) $r.Text
    [IO.File]::WriteAllText($cmLock, '2147483000', [Text.Encoding]::ASCII)
    $r = Run @('-Branch', 'task/CLOUD-TL1')
    Check 'GATE3 lock: a dead holder pid is taken over: merge done, lock removed, exit 0' ($r.Code -eq 0 -and (Head $work) -ne $before -and -not (Test-Path -LiteralPath $cmLock)) $r.Text

    # --- conflict abort
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    NewBranch 'T2' 'base.txt' "line1`nBRANCH`nline3`n"
    G $seed @('checkout', '-q', 'main') | Out-Null
    WriteFile (Join-Path $seed 'base.txt') "line1`nMAIN`nline3`n"
    G $seed @('commit', '-q', '-am', 'main change') | Out-Null
    G $seed @('push', '-q', 'origin', 'main') | Out-Null
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-T2')
    Check 'conflict: exit 2, CONFLICT, merge aborted, HEAD unchanged, tree clean' ($r.Code -eq 2 -and $r.Text -match 'CONFLICT' -and (Head $work) -eq $before -and @(G $work @('status', '--porcelain')).Count -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $work '.git/MERGE_HEAD'))) $r.Text

    # --- refusals
    NewBranch 'T3' 't3.txt' "t3`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    WriteFile (Join-Path $work 'base.txt') "dirty`n"
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-T3')
    Check 'dirty tree refusal: exit 2, REFUSE dirty, HEAD unchanged, file kept' ($r.Code -eq 2 -and $r.Text -match 'REFUSE working tree is dirty' -and (Head $work) -eq $before -and (Get-Content -LiteralPath (Join-Path $work 'base.txt') -Raw) -eq "dirty`n") $r.Text
    G $work @('checkout', '-q', '--', 'base.txt') | Out-Null
    WriteFile (Join-Path $work 'untracked.txt') "x`n"
    $r = Run @('-Branch', 'task/CLOUD-T3')
    Check 'untracked file also counts as dirty' ($r.Code -eq 2 -and $r.Text -match 'dirty') $r.Text
    Remove-Item -LiteralPath (Join-Path $work 'untracked.txt')
    G $work @('checkout', '-q', '-b', 'other') | Out-Null
    $r = Run @('-Branch', 'task/CLOUD-T3')
    Check 'not on main refusal: exit 2' ($r.Code -eq 2 -and $r.Text -match 'REFUSE not on main') $r.Text
    G $work @('checkout', '-q', 'main') | Out-Null
    G $work @('branch', '-q', '-D', 'other') | Out-Null

    # --- hostile arguments (malformed, oversize, wrong/missing, path/encoding abuse)
    $bad = @{
        'malformed name (not task/CLOUD-)' = 'task/OTHER-1'
        'wrong argument: main'             = 'main'
        'path abuse: dotdot'               = 'task/CLOUD-../../x'
        'injection chars'                  = 'task/CLOUD-1; calc'
        'non-ASCII name'                   = ('task/CLOUD-' + [char]0x00E9)
        'oversize name (3000 chars)'       = ('task/CLOUD-' + ('a' * 3000))
        'leading dash option lookalike'    = '--upload-pack=x'
        'lower-case prefix'                = 'task/cloud-T3'
    }
    foreach ($k in $bad.Keys) {
        $before = Head $work
        $r = Run @('-Branch', $bad[$k])
        Check "hostile: $k refused (exit 2, nothing changed)" ($r.Code -eq 2 -and (Head $work) -eq $before) "exit $($r.Code) $($r.Text)"
    }
    $r = Run @('-Branch', 'task/CLOUD-NOPE')
    Check 'hostile: well-formed but missing origin branch: exit 2' ($r.Code -eq 2 -and $r.Text -match 'does not exist') $r.Text
    $r = Run @()
    Check 'hostile: no arguments: exit 2 usage' ($r.Code -eq 2 -and $r.Text -match 'USAGE') $r.Text
    $r = Run @('-SyncOnly', '-Branch', 'task/CLOUD-T3')
    Check 'hostile: -SyncOnly with -Branch: exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-SyncOnly', '-DeleteBranch')
    Check 'hostile: -DeleteBranch without -Branch: exit 2' ($r.Code -eq 2) $r.Text
    $r = Cm @('-RepoPath', (Join-Path $tmp 'missing dir'), '-VerifyScript', $stubVerify, '-GitleaksCmd', $stubLeaks, '-Branch', 'task/CLOUD-T3')
    Check 'hostile: missing repo path: exit 2' ($r.Code -eq 2) $r.Text
    $r = Cm @('-RepoPath', $tmp, '-VerifyScript', $stubVerify, '-GitleaksCmd', $stubLeaks, '-Branch', 'task/CLOUD-T3')
    Check 'hostile: repo path that is not a git repo: exit 2' ($r.Code -eq 2) $r.Text
    $r = Cm @('-RepoPath', $work, '-VerifyScript', (Join-Path $tmp 'nope.ps1'), '-GitleaksCmd', $stubLeaks, '-Branch', 'task/CLOUD-T3')
    Check 'unreadable verify script fails closed before merging: exit 2' ($r.Code -eq 2 -and (Head $work) -eq (Head $work 'origin/main')) $r.Text
    $r = Cm @('-RepoPath', $work, '-VerifyScript', $stubVerify, '-GitleaksCmd', 'no-such-gitleaks-binary', '-Branch', 'task/CLOUD-T3')
    Check 'missing gitleaks fails closed before merging: exit 2' ($r.Code -eq 2 -and $r.Text -match 'gitleaks') $r.Text

    # --- diverged: origin has a commit local main lacks
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    WriteFile (Join-Path $seed 'remote-only.txt') "r`n"
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'remote only') | Out-Null
    G $seed @('push', '-q', 'origin', 'main') | Out-Null
    $before = Head $work
    $r = Run @('-Branch', 'task/CLOUD-T3')
    Check 'merge mode with origin ahead: DIVERGED exit 3, nothing touched' ($r.Code -eq 3 -and $r.Text -match 'DIVERGED' -and (Head $work) -eq $before) $r.Text
    $r = Run @('-SyncOnly')
    Check 'SyncOnly with origin ahead: DIVERGED exit 3, local HEAD and origin unchanged' ($r.Code -eq 3 -and $r.Text -match 'DIVERGED' -and (Head $work) -eq $before -and (Head $origin 'main') -ne $before) $r.Text
    # local also ahead (true divergence)
    WriteFile (Join-Path $work 'local-only.txt') "l`n"
    G $work @('add', '-A') | Out-Null
    G $work @('commit', '-q', '-m', 'local only') | Out-Null
    $localHead = Head $work
    $originHead = Head $origin 'main'
    $r = Run @('-SyncOnly')
    Check 'SyncOnly truly diverged: exit 3, nothing pushed, nothing reset' ($r.Code -eq 3 -and (Head $work) -eq $localHead -and (Head $origin 'main') -eq $originHead) $r.Text

    # --- SyncOnly happy paths: reconcile locally first (test-side), then local ahead -> push
    G $work @('reset', '-q', '--hard', 'origin/main') | Out-Null
    $r = Run @('-SyncOnly')
    Check 'SyncOnly up to date: exit 0' ($r.Code -eq 0 -and $r.Text -match 'up to date') $r.Text
    WriteFile (Join-Path $work 'ahead.txt') "a`n"
    G $work @('add', '-A') | Out-Null
    G $work @('commit', '-q', '-m', 'ahead') | Out-Null
    $env:STUB_LEAK_EXIT = '1'
    $r = Run @('-SyncOnly')
    Check 'SyncOnly with leaks: exit 1, nothing pushed' ($r.Code -eq 1 -and (Head $origin 'main') -ne (Head $work)) $r.Text
    $env:STUB_LEAK_EXIT = $null
    $r = Run @('-SyncOnly')
    Check 'SyncOnly local ahead: LEAKS none, PUBLISHED pr through a PR branch (origin main untouched), origin == local after the simulated merge' ($r.Code -eq 0 -and $r.Text -match 'LEAKS none' -and $r.Text -match 'PUBLISHED pr' -and $r.Text -notmatch 'PUSHED' -and (PubAtHead) -and $script:mainBefore -ne (Head $work) -and (Head $origin 'main') -eq (Head $work)) $r.Text

    # --- leased branch delete: a cloud push landing after the fetch must keep the branch
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    NewBranch 'T9' 't9.txt' "t9`n"
    $env:STUB_BUMP_DIR = $seed
    $env:STUB_BUMP_BRANCH = 'task/CLOUD-T9'
    $r = Run @('-Branch', 'task/CLOUD-T9', '-DeleteBranch')
    $env:STUB_BUMP_DIR = $null
    $env:STUB_BUMP_BRANCH = $null
    Check 'leased delete: branch moved after fetch -> exit 1, DELETE refused, branch kept, main push reported and done' ($r.Code -eq 1 -and $r.Text -match 'PUBLISHED pr' -and $r.Text -match 'DELETE refused' -and $r.Text -notmatch 'DELETED' -and (OriginHas 'task/CLOUD-T9') -and (Head $origin 'main') -eq (Head $work 'main')) $r.Text
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null

    # --- undo never discards owner edits made during the gate (reset --keep)
    NewBranch 'T10' 't10.txt' "t10`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $before = Head $work
    $env:STUB_VERIFY_EXIT = '1'
    $env:STUB_TOUCH = (Join-Path $work 'base.txt')
    $r = Run @('-Branch', 'task/CLOUD-T10')
    $env:STUB_VERIFY_EXIT = $null
    $env:STUB_TOUCH = $null
    $kept = Get-Content -LiteralPath (Join-Path $work 'base.txt') -Raw
    Check 'undo keeps an unrelated owner edit made during the gate: UNDONE, HEAD back, edit kept' ($r.Code -eq 1 -and $r.Text -match 'UNDONE' -and (Head $work) -eq $before -and $kept -match 'owner edit' -and -not (Test-Path -LiteralPath (Join-Path $work 't10.txt'))) $r.Text
    G $work @('checkout', '-q', '--', 'base.txt') | Out-Null
    NewBranch 'T11' 'base.txt' "line1`nMAIN`nline3-branch`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $before = Head $work
    $env:STUB_VERIFY_EXIT = '1'
    $env:STUB_TOUCH = (Join-Path $work 'base.txt')
    $r = Run @('-Branch', 'task/CLOUD-T11')
    $env:STUB_VERIFY_EXIT = $null
    $env:STUB_TOUCH = $null
    $kept = Get-Content -LiteralPath (Join-Path $work 'base.txt') -Raw
    Check 'undo with an owner edit on a merged file: UNDO FAILED, edit kept, nothing pushed' ($r.Code -eq 1 -and $r.Text -match 'UNDO FAILED' -and $kept -match 'owner edit' -and (Head $origin 'main') -eq $before) $r.Text
    G $work @('reset', '-q', '--hard', 'origin/main') | Out-Null

    # --- gitleaks config comes from the PRE-merge tree: a branch cannot allowlist its own secret
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $seed @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $fakeKey2 = 'ghp_' + ('Zq8xW2eR4tY6uI8oP0aS2dF4gH6jK8lZ0xC2')
    NewBranch 'T8' 't8.txt' ("token = `"$fakeKey2`"`n")
    $rep = Join-Path $tmp 'report.json'
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & gitleaks detect --source $seed "--log-opts=origin/main..origin/task/CLOUD-T8" --no-banner --exit-code 0 --report-format json --report-path $rep 2>&1 | Out-Null
    $ErrorActionPreference = $p
    $fps = @()
    if (Test-Path -LiteralPath $rep) { $fps = @((Get-Content -LiteralPath $rep -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object { $_.Fingerprint }) }
    Check 'harness: gitleaks flags the planted token and yields a fingerprint' ($fps.Count -ge 1) "report=$($fps -join ',')"
    G $seed @('checkout', '-q', 'task/CLOUD-T8') | Out-Null
    WriteFile (Join-Path $seed '.gitleaks.toml') "[extend]`nuseDefault = true`n[allowlist]`ndescription = 'branch controlled'`npaths = ['''.*''']`nregexes = ['''.*''']`n"
    WriteFile (Join-Path $seed '.gitleaksignore') (($fps -join "`n") + "`n")
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'allowlist own secret') | Out-Null
    G $seed @('push', '-q', 'origin', 'task/CLOUD-T8') | Out-Null
    G $seed @('checkout', '-q', 'main') | Out-Null
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $before = Head $work
    $r = Cm @('-RepoPath', $work, '-VerifyScript', $stubVerify, '-Branch', 'task/CLOUD-T8', '-DeleteBranch')
    Check 'branch-supplied .gitleaks.toml + .gitleaksignore cannot hide a token: exit 1, merge undone, nothing pushed, branch kept' ($r.Code -eq 1 -and $r.Text -match 'LEAKS found' -and (Head $work) -eq $before -and (Head $origin 'main') -eq $before -and (OriginHas 'task/CLOUD-T8')) $r.Text

    # --- pre-merge config with non-ASCII text is read intact (UTF-8)
    G $seed @('checkout', '-q', 'main') | Out-Null
    WriteFile (Join-Path $seed '.gitleaks.toml') ("# config with non-ASCII: " + [char]0x00E9 + [char]0x00FC + "`n[extend]`nuseDefault = true`n")
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'main gitleaks config') | Out-Null
    G $seed @('push', '-q', 'origin', 'main') | Out-Null
    NewBranch 'T12' 't12.txt' "plain`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $r = Cm @('-RepoPath', $work, '-VerifyScript', $stubVerify, '-Branch', 'task/CLOUD-T12')
    Check 'pre-merge UTF-8 .gitleaks.toml is honored, clean branch merges' ($r.Code -eq 0 -and $r.Text -match 'LEAKS none' -and $r.Text -match 'PUBLISHED pr') $r.Text

    # --- production defaults: verify script path, gitleaks command, no force push
    $ast = [Management.Automation.Language.Parser]::ParseFile($cm, [ref]$null, [ref]$null)
    $src = Get-Content -LiteralPath $cm -Raw -Encoding UTF8
    Check 'default VerifyScript resolves to scripts/verify.ps1 that exists' ((Test-Path -LiteralPath (Join-Path (Split-Path $cm -Parent) 'verify.ps1')) -and $src -match "Join-Path \`$PSScriptRoot 'verify\.ps1'") ''
    $defGl = ($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'GitleaksCmd' }).DefaultValue.Value
    Check 'default GitleaksCmd is gitleaks and resolves on PATH' ($defGl -eq 'gitleaks' -and [bool](Get-Command $defGl -ErrorAction SilentlyContinue)) "default=$defGl"
    Check 'script never uses a bare force push (only an explicit --force-with-lease=<ref>:<sha> for the branch delete)' ($src -notmatch '--force(?!-with-lease=)' -and $src -notmatch "push[^\n]*'\+" -and $src -match '--force-with-lease=') ''
    Check 'script has no Invoke-Expression and no AI/model calls' ($src -notmatch 'Invoke-Expression|\biex\b|ollama|claude ') ''

    # --- real gitleaks (production default command) on the throwaway repo
    NewBranch 'T6' 't6.txt' "plain text`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $r = Cm @('-RepoPath', $work, '-VerifyScript', $stubVerify, '-Branch', 'task/CLOUD-T6')
    SimMerge
    Check 'real gitleaks default on a clean branch: LEAKS none, exit 0, PUBLISHED pr' ($r.Code -eq 0 -and $r.Text -match 'LEAKS none' -and $r.Text -match 'PUBLISHED pr') $r.Text
    $fakeKey = 'ghp_' + ('aB3dE5gH7jK9mN1pQ3sT5vW7yZ9bC1dE3fG5')
    NewBranch 'T7' 't7.txt' ("token = `"$fakeKey`"`n")
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $before = Head $work
    $r = Cm @('-RepoPath', $work, '-VerifyScript', $stubVerify, '-Branch', 'task/CLOUD-T7')
    Check 'real gitleaks default detects a planted token: exit 1, merge undone, not pushed' ($r.Code -eq 1 -and $r.Text -match 'LEAKS found' -and (Head $work) -eq $before -and (Head $origin 'main') -eq $before) $r.Text

    # --- SYNC3: with a gh on PATH the PR is created and auto-merge enabled; origin main stays untouched
    NewBranch 'GH1' 'gh1.txt' "gh1`n"
    G $work @('pull', '-q', '--ff-only', 'origin', 'main') | Out-Null
    $ghBin = Join-Path $tmp 'fakegh'; New-Item -ItemType Directory -Path $ghBin | Out-Null
    $ghCmd = @('@echo off', 'echo %* >>"%~dp0gh.log"', 'if "%1"=="pr" if "%2"=="create" (echo https://github.com/selftest/repo/pull/7 & exit /b 0)', 'exit /b 0')
    [IO.File]::WriteAllText((Join-Path $ghBin 'gh.cmd'), (($ghCmd -join "`r`n") + "`r`n"), [Text.Encoding]::ASCII)
    $oldPath = $env:PATH; $env:PATH = $ghBin + ';' + $env:PATH
    try { $r = RunRaw @('-Branch', 'task/CLOUD-GH1') } finally { $env:PATH = $oldPath }
    $mainAfter = Head $origin 'main'
    SimMerge
    $ghLog = ''; if (Test-Path -LiteralPath (Join-Path $ghBin 'gh.log')) { $ghLog = [IO.File]::ReadAllText((Join-Path $ghBin 'gh.log')) }
    Check 'gh on PATH: exit 0, PR created and auto-merge enabled, PUBLISHED pr ... auto-merge on, origin main untouched by the script' ($r.Code -eq 0 -and $ghLog -match 'pr create' -and $ghLog -match 'pr merge 7 .*--auto' -and $r.Text -match 'PUBLISHED pr [0-9a-f]{7} PR https://github.com/selftest/repo/pull/7 auto-merge on' -and $mainAfter -eq $script:mainBefore -and (PubAtHead)) "$($r.Text) $ghLog"

    # --- SYNC3: the publish helper missing next to the script fails closed before anything is merged
    NewBranch 'NH1' 'nh1.txt' "nh1`n"
    $nhDir = Join-Path $tmp 'nohelper'; New-Item -ItemType Directory -Path $nhDir | Out-Null
    Copy-Item -LiteralPath $cm -Destination $nhDir
    $before = Head $work
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File (Join-Path $nhDir 'cloud-merge.ps1') -RepoPath $work -VerifyScript $stubVerify -GitleaksCmd $stubLeaks -Branch task/CLOUD-NH1 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    Check 'publish helper missing: exit 2 USAGE, nothing merged, nothing published' ($code -eq 2 -and ($o -join ' ') -match 'publish-main-pr' -and (Head $work) -eq $before -and @(G $origin @('for-each-ref', 'refs/heads/publish')).Count -eq 0) ($o -join ' ')
}
catch {
    Check 'self-test harness' $false $_.Exception.Message
}
finally {
    $env:STUB_LEAK_EXIT = $null
    $env:STUB_VERIFY_EXIT = $null
    $full = [IO.Path]::GetFullPath($tmp)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if ($full.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and (Split-Path $full -Leaf) -like 'ryzhuk-cloudmerge-*' -and (Test-Path -LiteralPath $full)) {
        Get-ChildItem -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { if ($_.Attributes -band [IO.FileAttributes]::ReadOnly) { $_.Attributes = 'Normal' } }
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($script:fails -gt 0) { Write-Output "cloud-merge-selftest FAIL: $($script:fails) case(s)"; exit 1 }
Write-Output 'cloud-merge-selftest PASS'
exit 0
