<#
.SYNOPSIS
  Self-test of scripts/publish-main-pr.ps1 (SYNC3). Works ONLY on throwaway repos under %TEMP%: a local bare repo is "origin" (its URL is a
  fake https://github.com/selftest/repo.git rewritten to the bare path by url.<path>.insteadOf, which the helper never reads), `gh` is a fake
  gh.cmd (it logs its arguments next to itself). The real repo, real origin and real gh auth are never touched.
  Prints PASS/FAIL per case, exit 1 on any FAIL.   -Only <case prefix> runs the cases whose id starts with the prefix (e.g. PB1).
#>
param([string]$Only = '')

$ErrorActionPreference = 'Stop'
$pub = Join-Path (Split-Path $PSScriptRoot -Parent) 'publish-main-pr.ps1'
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ('publish-pr-st-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object Text.UTF8Encoding($false)
$env:GIT_AUTHOR_NAME = 'T'; $env:GIT_AUTHOR_EMAIL = 't@example.invalid'
$env:GIT_COMMITTER_NAME = 'T'; $env:GIT_COMMITTER_EMAIL = 't@example.invalid'
$env:GIT_TERMINAL_PROMPT = '0'
$uni = ' ' + [char]0x00FC + [char]0x00EF + [char]0x043F
$canary = 'ghp_canarycanarycanarycanary1234567890'
$gitDir = Split-Path (Get-Command git -CommandType Application | Select-Object -First 1).Source -Parent
$sysDir = Join-Path $env:SystemRoot 'System32'
$noGhPath = $gitDir + ';' + $sysDir

function Want([string]$id) { return ($Only -eq '' -or $id.StartsWith($Only, [StringComparison]::OrdinalIgnoreCase) -or $Only.StartsWith($id, [StringComparison]::OrdinalIgnoreCase)) }
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Q([string]$a) {
    if ($a.Length -gt 0 -and $a -notmatch '[\s"]') { return $a }
    $sb = New-Object Text.StringBuilder; [void]$sb.Append('"'); $bs = 0
    foreach ($c in $a.ToCharArray()) {
        if ($c -eq [char]92) { $bs++ }
        elseif ($c -eq [char]34) { [void]$sb.Append('\', $bs * 2 + 1); [void]$sb.Append('"'); $bs = 0 }
        else { if ($bs -gt 0) { [void]$sb.Append('\', $bs); $bs = 0 }; [void]$sb.Append($c) }
    }
    if ($bs -gt 0) { [void]$sb.Append('\', $bs * 2) }
    [void]$sb.Append('"'); return $sb.ToString()
}
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" }); $script:gx = $LASTEXITCODE } finally { $ErrorActionPreference = $p }
    return $o
}
function Sha([string]$dir, [string]$rev) { return ((G $dir @('rev-parse', '--verify', $rev)) | Select-Object -First 1) }
function Commit([string]$work, [string]$file, [string]$text, [string]$msg = 'c') {
    [IO.File]::WriteAllText((Join-Path $work $file), $text, $utf8)
    [void](G $work @('add', '--', $file)); [void](G $work @('commit', '-q', '-m', $msg))
}
# fixture: <root>\origin.git (bare) + <root>\work (main, pushed; origin URL is the fake GitHub URL) + <root>\fakegh + <root>\home; main is then one commit ahead
function New-Fix([string]$name, [string]$suffix = '', [bool]$ahead = $true) {
    $root = Join-Path $tmpRoot ($name + $suffix)
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $o = Join-Path $root 'origin.git'; $w = Join-Path $root 'work'; $bin = Join-Path $root 'fakegh'; $h = Join-Path $root 'home'
    New-Item -ItemType Directory -Path $bin, $h -Force | Out-Null
    [void](G $root @('init', '-q', '--bare', '-b', 'main', $o))
    [void](G $root @('init', '-q', '-b', 'main', $w))
    [void](G $w @('config', 'core.autocrlf', 'false'))
    [void](G $w @('remote', 'add', 'origin', $o))
    Commit $w 'README.md' "hello`n" 'init'
    [void](G $w @('push', '-q', '-u', 'origin', 'main'))
    [void](G $w @('remote', 'set-url', 'origin', 'https://github.com/selftest/repo.git'))
    [void](G $w @('config', ('url.' + ($o -replace '\\', '/') + '.insteadOf'), 'https://github.com/selftest/repo.git'))
    $cmd = @(
        '@echo off',
        'echo %* >>"%~dp0gh.log"',
        'echo [%GH_TOKEN%]>>"%~dp0token.log"',
        'if "%1"=="auth" (if exist "%~dp0auth.fail" exit /b 1)',
        'if "%1"=="auth" exit /b 0',
        'if "%1"=="pr" if "%2"=="list" (if exist "%~dp0list.json" type "%~dp0list.json")',
        'if "%1"=="pr" if "%2"=="list" exit /b 0',
        'if "%1"=="pr" if "%2"=="view" (if exist "%~dp0view.json" type "%~dp0view.json")',
        'if "%1"=="pr" if "%2"=="view" exit /b 0',
        'if "%1"=="pr" if "%2"=="create" (echo https://github.com/selftest/repo/pull/7 & exit /b 0)',
        'if "%1"=="pr" if "%2"=="merge" if exist "%~dp0noauto" goto noauto',
        'if "%1"=="pr" if "%2"=="merge" if exist "%~dp0merge.fail" (echo gh failed for token %GH_TOKEN% 1>&2 & exit /b 1)',
        'exit /b 0',
        ':noauto',
        'echo %* | findstr /c:" --auto " >nul',
        'if errorlevel 1 goto direct',
        'echo GraphQL: Auto merge is not allowed for this repository (enablePullRequestAutoMerge) 1>&2',
        'exit /b 1',
        ':direct',
        'if not exist "%~dp0direct.fail" exit /b 0',
        'echo GraphQL: Required status check build is expected, token %GH_TOKEN% 1>&2',
        'exit /b 1')
    [IO.File]::WriteAllText((Join-Path $bin 'gh.cmd'), (($cmd -join "`r`n") + "`r`n"), [Text.Encoding]::ASCII)
    if ($ahead) { Commit $w 'a.txt' "one`n" 'ahead 1' }
    return @{ Root = $root; Work = $w; Origin = $o; Bin = $bin; Home = $h; GhPath = ($bin + ';' + $gitDir + ';' + $sysDir) }
}
function GhLog($fx) { $f = Join-Path $fx.Bin 'gh.log'; if (Test-Path -LiteralPath $f) { return [IO.File]::ReadAllText($f) } else { return '' } }
function OHas($fx, [string]$branch) { [void](G $fx.Origin @('rev-parse', '--verify', '--quiet', "refs/heads/$branch")); return ($script:gx -eq 0) }
function OSha($fx, [string]$ref) { return (Sha $fx.Origin $ref) }
function Br($fx) { return ('publish/main-' + (Sha $fx.Work 'refs/heads/main').Substring(0, 12)) }
function RunPub($fx, [string[]]$a, [hashtable]$envx = @{}, [int]$timeout = 120) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
    $psi.Arguments = (@('-NoProfile', '-File', $pub) + $a | ForEach-Object { Q ([string]$_) }) -join ' '
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardInput = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    $psi.WorkingDirectory = $fx.Root
    $psi.EnvironmentVariables['USERPROFILE'] = $fx.Home
    $psi.EnvironmentVariables['PATH'] = $fx.GhPath
    foreach ($k in $envx.Keys) { if ($null -eq $envx[$k]) { [void]$psi.EnvironmentVariables.Remove($k) } else { $psi.EnvironmentVariables[$k] = [string]$envx[$k] } }
    $p = [Diagnostics.Process]::Start($psi)
    $to = $p.StandardOutput.ReadToEndAsync(); $te = $p.StandardError.ReadToEndAsync(); $p.StandardInput.Close()
    if (-not $p.WaitForExit($timeout * 1000)) { try { $p.Kill() } catch { }; return [pscustomobject]@{ Code = -99; Text = 'TIMEOUT of the test harness' } }
    [void]$to.Wait(5000); [void]$te.Wait(5000)
    return [pscustomobject]@{ Code = $p.ExitCode; Text = ($to.Result + $te.Result) }
}
function Pub($fx, [string[]]$extra = @(), [hashtable]$envx = @{}, [string]$sha = '') {
    if (-not $sha) { $sha = Sha $fx.Work 'refs/heads/main' }
    return (RunPub $fx (@('-Repo', $fx.Work, '-Sha', $sha) + $extra) $envx)
}
function Snap($fx) { return ((G $fx.Origin @('for-each-ref', '--format=%(refname) %(objectname)')) -join "`n") }

try {
    New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null
    if (-not (Test-Path -LiteralPath $pub -PathType Leaf)) { Write-Output 'NOTE scripts/publish-main-pr.ps1 does not exist yet' }

    # ---------------------------------------------------------------- PB1 ahead + fake gh (production defaults: only -Repo and -Sha)
    if (Want 'PB1') {
        $fx = New-Fix 'pb1'; $sha = Sha $fx.Work 'refs/heads/main'; $oMain = OSha $fx 'refs/heads/main'; $br = Br $fx
        $r = Pub $fx @() @{ GH_TOKEN = $canary }
        $log = GhLog $fx
        Check 'PB1 ahead main + fake gh: exit 0, publish branch on origin at the sha, origin main unchanged' ($r.Code -eq 0 -and (OSha $fx "refs/heads/$br") -ceq $sha -and (OSha $fx 'refs/heads/main') -ceq $oMain) "code=$($r.Code) $($r.Text)"
        Check 'PB1 gh was called with pr create (base main, head, default title) and pr merge --auto --merge' ($log -match 'pr create' -and $log -match '--base main' -and $log -match ('--head ' + [regex]::Escape($br)) -and $log -match ('Publish main ' + $sha.Substring(0, 12)) -and $log -match 'pr merge 7 .*--auto --merge') $log
        Check 'PB1 pr merge is pinned: --match-head-commit <the scanned sha>' ($log -match ('--auto --merge --match-head-commit ' + $sha + '(\s|$)')) $log
        Check 'PB1 prints the PR line with auto-merge on' ($r.Text -match '(?m)^PR https://github\.com/selftest/repo/pull/7 auto-merge on') $r.Text
        Check 'PB1 the token reached gh only and is never printed' ((Get-Content -LiteralPath (Join-Path $fx.Bin 'token.log') -Raw) -match [regex]::Escape($canary) -and $r.Text -notmatch [regex]::Escape($canary))
        $r2 = Pub $fx
        Check 'PB1b replay: the same branch is reused, exit 0, origin main still unchanged' ($r2.Code -eq 0 -and $r2.Text -match "BRANCH $([regex]::Escape($br)) reused" -and (OSha $fx 'refs/heads/main') -ceq $oMain) "code=$($r2.Code) $($r2.Text)"
    }
    # ---------------------------------------------------------------- PB2 no gh on PATH
    if (Want 'PB2') {
        $fx = New-Fix 'pb2'; $sha = Sha $fx.Work 'refs/heads/main'; $br = Br $fx
        $r = Pub $fx @() @{ PATH = $noGhPath }
        Check 'PB2 no gh: branch pushed, PR NEEDED with the exact compare URL, exit 0' ($r.Code -eq 0 -and (OSha $fx "refs/heads/$br") -ceq $sha -and $r.Text -match ('(?m)^PR NEEDED https://github\.com/selftest/repo/compare/main\.\.\.' + [regex]::Escape($br) + '\s*$')) "code=$($r.Code) $($r.Text)"
        $fy = New-Fix 'pb2b'; New-Item -ItemType File -Path (Join-Path $fy.Bin 'auth.fail') | Out-Null
        $r = Pub $fy
        Check 'PB2b gh auth status fails: PR NEEDED, exit 0, no pr create' ($r.Code -eq 0 -and $r.Text -match '(?m)^PR NEEDED ' -and (GhLog $fy) -notmatch 'pr create') "code=$($r.Code) $($r.Text)"
    }
    # ---------------------------------------------------------------- PB3 / PB4 existing publish branch
    if (Want 'PB3') {
        $fx = New-Fix 'pb3'; $br = Br $fx; $oldTip = OSha $fx 'refs/heads/main'
        [void](G $fx.Origin @('update-ref', "refs/heads/$br", $oldTip))
        $before = Snap $fx
        $r = Pub $fx
        Check 'PB3 branch exists at another sha: STOP, nothing pushed, exit 1, no gh call' ($r.Code -eq 1 -and $r.Text -match 'STOP 1' -and (Snap $fx) -ceq $before -and (GhLog $fx) -eq '') "code=$($r.Code) $($r.Text)"
    }
    if (Want 'PB4') {
        $fx = New-Fix 'pb4'; $br = Br $fx; $sha = Sha $fx.Work 'refs/heads/main'
        [void](G $fx.Work @('push', '-q', 'origin', "${sha}:refs/heads/$br"))
        $r = Pub $fx
        Check 'PB4 branch exists at the same sha: reused, exit 0, PR opened' ($r.Code -eq 0 -and $r.Text -match 'BRANCH .* reused' -and $r.Text -match 'auto-merge on') "code=$($r.Code) $($r.Text)"
    }
    # ---------------------------------------------------------------- PB5 preconditions
    if (Want 'PB5') {
        $fx = New-Fix 'pb5'; $scanned = Sha $fx.Work 'refs/heads/main'
        Commit $fx.Work 'b.txt' "two`n" 'moved after the scan'
        $before = Snap $fx
        $r = Pub $fx @() @{} $scanned
        Check 'PB5 main moved after the scan (rev-parse main != -Sha): refused exit 1, nothing pushed' ($r.Code -eq 1 -and (Snap $fx) -ceq $before -and (GhLog $fx) -eq '') "code=$($r.Code) $($r.Text)"
        $fd = New-Fix 'pb5d'
        $other = Join-Path $fd.Root 'other'
        [void](G $fd.Root @('clone', '-q', $fd.Origin, $other))
        Commit $other 'o.txt' "theirs`n" 'origin moved'
        [void](G $other @('push', '-q', 'origin', 'main'))
        $before = Snap $fd
        $r = Pub $fd
        Check 'PB5b origin/main is not an ancestor (diverged): refused exit 1, nothing pushed' ($r.Code -eq 1 -and $r.Text -match 'not an ancestor' -and (Snap $fd) -ceq $before) "code=$($r.Code) $($r.Text)"
        $fe = New-Fix 'pb5e' '' $false
        $r = Pub $fe
        Check 'PB5c main equals origin/main: nothing to publish, exit 0, no branch, no gh call' ($r.Code -eq 0 -and $r.Text -match 'nothing to publish' -and (GhLog $fe) -eq '' -and @(G $fe.Origin @('for-each-ref', 'refs/heads/publish')).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    # ---------------------------------------------------------------- PB6 hostile origin URL (exit 2, nothing pushed)
    if (Want 'PB6') {
        $leak = New-Fix 'pb6l'; $pw = 'S3cretPw9zq'
        foreach ($leakUrl in @("https://user:$pw@evil.example/selftest/repo.git", "https://user:$pw@github.com/selftest/repo.git", "https://user:$pw/x@github.com/selftest/repo.git", "ftp://tok$pw@evil.example/selftest/repo.git")) {
            [void](G $leak.Work @('remote', 'set-url', 'origin', $leakUrl))
            $r = Pub $leak
            Check "PB6l rejected origin URL with userinfo '$($leakUrl -replace [regex]::Escape($pw), '<pw>')': exit 2 and the password / userinfo is never printed" ($r.Code -eq 2 -and $r.Text -notmatch [regex]::Escape($pw) -and $r.Text -notmatch 'user:') "code=$($r.Code) $($r.Text)"
        }
        foreach ($bad in @('https://evil.example/selftest/repo.git', 'https://user:pw@github.com/selftest/repo.git', 'git@github.com:selftest/repo/extra', 'git@gist.github.com:selftest/repo.git', 'https://github.com/selftest/..', 'https://github.com/selftest/repo.git?x=1', 'file:///C:/x/y', 'C:/x/y')) {
            $fx = New-Fix 'pb6'  ('-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
            [void](G $fx.Work @('remote', 'set-url', 'origin', $bad))
            $before = Snap $fx
            $r = Pub $fx
            Check "PB6 origin URL '$bad': exit 2, nothing pushed" ($r.Code -eq 2 -and (Snap $fx) -ceq $before -and (GhLog $fx) -eq '') "code=$($r.Code) $($r.Text)"
        }
        foreach ($good in @('git@github.com:selftest/repo.git', 'ssh://git@github.com/selftest/repo', 'https://github.com/selftest/repo')) {
            $fx = New-Fix 'pb6g' ('-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
            [void](G $fx.Work @('remote', 'set-url', 'origin', $good))
            [void](G $fx.Work @('config', ('url.' + ($fx.Origin -replace '\\', '/') + '.insteadOf'), $good))
            $r = Pub $fx @() @{ PATH = $noGhPath }
            Check "PB6g origin URL form '$good' is accepted: PR NEEDED naming selftest/repo, exit 0" ($r.Code -eq 0 -and $r.Text -match 'github\.com/selftest/repo/compare/main\.\.\.publish/main-') "code=$($r.Code) $($r.Text)"
        }
    }
    # ---------------------------------------------------------------- PB7 title
    if (Want 'PB7') {
        $fx = New-Fix 'pb7'; $before = Snap $fx
        foreach ($t in @("a`nb", "a`r`nb", 'say "hi"', "it's", 'a`b', 'a$b', 'a&b', 'a|b', 'a%b', ("x" * 201))) {
            $r = Pub $fx @('-Title', $t)
            Check ("PB7 hostile -Title '" + (($t -replace "[\x00-\x1f]", '?') -replace '^(.{12}).*', '$1') + "': exit 2, nothing pushed") ($r.Code -eq 2 -and (Snap $fx) -ceq $before -and (GhLog $fx) -eq '') "code=$($r.Code) $($r.Text)"
        }
        $r = Pub $fx @('-Title', ('Fix ' + $uni.Trim() + ' (part 2): x' + ('y' * 150)))
        Check 'PB7b non-ASCII title within the limits is accepted, exit 0' ($r.Code -eq 0 -and (GhLog $fx) -match 'pr create') "code=$($r.Code) $($r.Text)"
    }
    # ---------------------------------------------------------------- PB8 -Sha, other arguments, -Repo
    if (Want 'PB8') {
        $fx = New-Fix 'pb8'; $sha = Sha $fx.Work 'refs/heads/main'; $before = Snap $fx
        foreach ($bad in @('abc', $sha.ToUpperInvariant(), ($sha + '0'), $sha.Substring(0, 39), "$sha;calc", 'HEAD', 'refs/heads/main', ($sha.Substring(0, 39) + 'g'))) {
            $r = RunPub $fx @('-Repo', $fx.Work, '-Sha', $bad)
            Check "PB8 -Sha '$bad': exit 2, nothing pushed" ($r.Code -eq 2 -and (Snap $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
        }
        $r = RunPub $fx @('-Repo', $fx.Work)
        Check 'PB8b -Sha missing: exit 2' ($r.Code -eq 2)
        $r = RunPub $fx @('-Repo', $fx.Work, '-Sha', $sha, '-Force')
        Check 'PB8c unknown argument -Force: exit 2, nothing pushed' ($r.Code -eq 2 -and (Snap $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
        $r = RunPub $fx @('-Repo', $fx.Work, '-Sha', $sha, '-Sha', $sha)
        Check 'PB8d duplicated -Sha fails at parameter binding (non-zero), nothing pushed' ($r.Code -ne 0 -and (Snap $fx) -ceq $before) "code=$($r.Code)"
        $wt = Join-Path $fx.Root 'linked'
        [void](G $fx.Work @('worktree', 'add', '-q', '-b', 'wtb', $wt))
        foreach ($badRepo in @('work', '..\work', ($fx.Work + '\..\work'), ('\\?\' + $fx.Work), ($fx.Work + ':stream'), (Join-Path $fx.Root 'missing'), $wt, '', ($fx.Work + "`t"))) {
            $r = RunPub $fx @('-Repo', $badRepo, '-Sha', $sha)
            Check "PB8e -Repo '$($badRepo -replace "`t", '<TAB>')': exit 2, nothing pushed" ($r.Code -eq 2 -and (Snap $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
        }
    }
    # ---------------------------------------------------------------- PB9 gh failures, existing PR, token scrubbing
    if (Want 'PB9') {
        $fx = New-Fix 'pb9'; $br = Br $fx
        New-Item -ItemType File -Path (Join-Path $fx.Bin 'merge.fail') | Out-Null
        $r = Pub $fx @() @{ GH_TOKEN = $canary; GITHUB_TOKEN = $canary }
        Check 'PB9 pr merge --auto refused: exit 1, auto-merge FAILED, branch stays pushed, token not printed' ($r.Code -eq 1 -and $r.Text -match 'auto-merge FAILED' -and (OHas $fx $br) -and $r.Text -notmatch [regex]::Escape($canary)) "code=$($r.Code) $($r.Text)"
        Check 'PB9 another merge error: no direct-merge fallback (exactly one pr merge call)' ([regex]::Matches((GhLog $fx), 'pr merge').Count -eq 1) (GhLog $fx)
        $fy = New-Fix 'pb9y'
        $shaY = Sha $fy.Work 'refs/heads/main'
        [IO.File]::WriteAllText((Join-Path $fy.Bin 'list.json'), ('[{"number":7,"url":"https://github.com/selftest/repo/pull/7","headRefOid":"' + $shaY + '","isCrossRepository":false}]'), $utf8)
        $r = Pub $fy
        Check 'PB9b an open same-repo PR whose head is the scanned sha: reused (no pr create), pinned auto-merge enabled, exit 0' ($r.Code -eq 0 -and (GhLog $fy) -notmatch 'pr create' -and (GhLog $fy) -match ('pr merge 7 .*--match-head-commit ' + $shaY) -and $r.Text -match 'auto-merge on') "code=$($r.Code) $($r.Text) $(GhLog $fy)"
        $fz = New-Fix 'pb9z'
        [IO.File]::WriteAllText((Join-Path $fz.Bin 'list.json'), '[{"number":7,"url":"https://evil.example/pull/7"}]', $utf8)
        $r = Pub $fz
        Check 'PB9c a PR list with a foreign URL is not trusted: exit 1, no pr merge' ($r.Code -eq 1 -and (GhLog $fz) -notmatch 'pr merge') "code=$($r.Code) $($r.Text)"
        $fw = New-Fix 'pb9w'
        [IO.File]::WriteAllText((Join-Path $fw.Bin 'list.json'), '{{not json', $utf8)
        $r = Pub $fw
        Check 'PB9d unreadable pr list output fails closed: exit 1, no pr create / merge' ($r.Code -eq 1 -and (GhLog $fw) -notmatch 'pr create|pr merge') "code=$($r.Code) $($r.Text)"
    }
    # PB9e/f/g: a reusable PR must have headRefOid == -Sha and be same-repo; anything else is refused before any merge
    if (Want 'PB9') {
        $variants = @(
            @{ n = 'a foreign headRefOid (branch moved after the scan)'; j = '[{"number":7,"url":"https://github.com/selftest/repo/pull/7","headRefOid":"{0}","isCrossRepository":false}]'; oid = ('0' * 40) },
            @{ n = 'a cross-repository (fork) PR with the same head name'; j = '[{"number":7,"url":"https://github.com/selftest/repo/pull/7","headRefOid":"{0}","isCrossRepository":true}]'; oid = '' },
            @{ n = 'no headRefOid / isCrossRepository fields (unreadable origin)'; j = '[{"number":7,"url":"https://github.com/selftest/repo/pull/7"}]'; oid = '' },
            @{ n = 'a good PR followed by a foreign one'; j = '[{"number":7,"url":"https://github.com/selftest/repo/pull/7","headRefOid":"{0}","isCrossRepository":false},{"number":8,"url":"https://github.com/selftest/repo/pull/8","headRefOid":"' + ('1' * 40) + '","isCrossRepository":false}]'; oid = '' })
        $k = 0
        foreach ($v in $variants) {
            $k++
            $fq = New-Fix 'pb9q' "-$k"; $shaQ = Sha $fq.Work 'refs/heads/main'
            $oid = if ($v.oid) { $v.oid } else { $shaQ }
            [IO.File]::WriteAllText((Join-Path $fq.Bin 'list.json'), ($v.j -replace '\{0\}', $oid), $utf8)
            $r = Pub $fq
            Check "PB9e$k $($v.n): STOP exit 1, no pr create / pr merge" ($r.Code -eq 1 -and $r.Text -match 'STOP 1' -and (GhLog $fq) -notmatch 'pr create|pr merge') "code=$($r.Code) $($r.Text)"
        }
    }
    # ---------------------------------------------------------------- PB11/PB12 auto-merge not allowed by the repository: one pinned direct merge
    function View($fx, [string]$json) { New-Item -ItemType File -Path (Join-Path $fx.Bin 'noauto') -Force | Out-Null; if ($json) { [IO.File]::WriteAllText((Join-Path $fx.Bin 'view.json'), $json, [Text.Encoding]::ASCII) } }
    if (Want 'PB11') {
        $fx = New-Fix 'pb11'; $sha = Sha $fx.Work 'refs/heads/main'
        View $fx ('{"headRefOid":"' + $sha + '","mergeStateStatus":"CLEAN"}')
        $r = Pub $fx @() @{ GH_TOKEN = $canary; GITHUB_TOKEN = $canary }
        $calls = @((GhLog $fx) -split "`r?`n" | Where-Object { $_ -match '^pr merge' })
        Check 'PB11 auto merge not allowed: direct merge, PR <url> merged, exit 0, token not printed' ($r.Code -eq 0 -and $r.Text -match '(?m)^PR https://github\.com/selftest/repo/pull/7 merged\s*$' -and $r.Text -notmatch [regex]::Escape($canary)) "code=$($r.Code) $($r.Text)"
        Check 'PB11 two pr merge calls; the second is pinned to the sha and has no --auto' ($calls.Count -eq 2 -and $calls[0] -match ' --auto ' -and $calls[1] -match ('--merge --match-head-commit ' + $sha + '(\s|$)') -and $calls[1] -notmatch '--auto') ($calls -join ' | ')
    }
    if (Want 'PB12') {
        $fx = New-Fix 'pb12'; $br = Br $fx
        View $fx ('{"headRefOid":"' + (Sha $fx.Work 'refs/heads/main') + '","mergeStateStatus":"HAS_HOOKS"}')
        New-Item -ItemType File -Path (Join-Path $fx.Bin 'direct.fail') | Out-Null
        $r = Pub $fx @() @{ GH_TOKEN = $canary; GITHUB_TOKEN = $canary }
        Check 'PB12 direct merge refused: PR <url> merge FAILED, STOP 1 gh pr merge failed, exit 1, branch stays pushed, token not printed' ($r.Code -eq 1 -and $r.Text -match '(?m)^PR https://github\.com/selftest/repo/pull/7 merge FAILED' -and $r.Text -match '(?m)^STOP 1 gh pr merge failed: ' -and (OHas $fx $br) -and $r.Text -notmatch [regex]::Escape($canary)) "code=$($r.Code) $($r.Text)"
        Check 'PB12 exactly two pr merge calls' ([regex]::Matches((GhLog $fx), 'pr merge').Count -eq 2) (GhLog $fx)
    }
    # PB13: the token bypasses rulesets, so a PR GitHub does not report as ready is never merged directly
    if (Want 'PB13') {
        $k = 0
        foreach ($v in @(@{ n = 'state UNKNOWN'; s = 'UNKNOWN'; h = '' }, @{ n = 'state BLOCKED'; s = 'BLOCKED'; h = '' }, @{ n = 'state clean in lower case'; s = 'clean'; h = '' },
                @{ n = 'head is another sha'; s = 'CLEAN'; h = ('0' * 40) }, @{ n = 'unreadable pr view'; s = '-'; h = '' }, @{ n = 'empty pr view'; s = ''; h = '' })) {
            $k++; $fq = New-Fix 'pb13' "$k"; $br = Br $fq; $h = $v.h
            if (-not $h) { $h = Sha $fq.Work 'refs/heads/main' }
            $json = '{"headRefOid":"' + $h + '","mergeStateStatus":"' + $v.s + '"}'
            if ($v.s -eq '-') { $json = 'not json' } elseif ($v.s -eq '') { $json = '' }
            View $fq $json
            $r = Pub $fq @() @{ GH_TOKEN = $canary }
            Check "PB13$k $($v.n): merge NOT READY, STOP 1, exit 1, one pr merge call only, branch stays pushed" ($r.Code -eq 1 -and $r.Text -match '(?m)^PR https://github\.com/selftest/repo/pull/7 merge NOT READY' -and $r.Text -match '(?m)^STOP 1 ' -and [regex]::Matches((GhLog $fq), 'pr merge').Count -eq 1 -and (OHas $fq $br) -and $r.Text -notmatch [regex]::Escape($canary)) "code=$($r.Code) $($r.Text)"
        }
    }
    # ---------------------------------------------------------------- PB10 odd content, non-ASCII path, WhatIf
    if (Want 'PB10') {
        $fx = New-Fix 'pb10' $uni
        $w = $fx.Work
        [IO.File]::WriteAllBytes((Join-Path $w 'bom.txt'), [byte[]]([byte[]]@(0xEF, 0xBB, 0xBF) + $utf8.GetBytes("line1`r`nline2`r`n")))
        [void](G $w @('add', '--', 'bom.txt'))
        $msg = ('subject with & | < > % ^ and ' + $uni + ' ' + ('z' * 400))
        [void](G $w @('commit', '-q', '-m', $msg))
        $sha = Sha $w 'refs/heads/main'; $br = Br $fx
        $r = Pub $fx
        Check 'PB10 non-ASCII repo path, BOM+CRLF file, hostile 400-char commit subject: exit 0, branch at the sha, PR opened' ($r.Code -eq 0 -and (OSha $fx "refs/heads/$br") -ceq $sha -and $r.Text -match 'auto-merge on') "code=$($r.Code) $($r.Text)"
        Check 'PB10 the subject never reaches the gh command line (body goes through a file)' ((GhLog $fx) -notmatch 'zzzz' -and (GhLog $fx) -match '--body-file')
        $fy = New-Fix 'pb10w'; $before = Snap $fy
        $r = Pub $fy @('-WhatIf')
        Check 'PB10b -WhatIf: WOULD lines, exit 0, nothing pushed, gh never called' ($r.Code -eq 0 -and $r.Text -match 'WOULD push' -and (Snap $fy) -ceq $before -and (GhLog $fy) -eq '') "code=$($r.Code) $($r.Text)"
        $fz = New-Fix 'pb10n'
        for ($i = 0; $i -lt 60; $i++) { Commit $fz.Work "n$i.txt" "$i`n" "commit number $i" }
        $r = Pub $fz
        Check 'PB10c 61 commits ahead: published, exit 0' ($r.Code -eq 0 -and $r.Text -match 'auto-merge on') "code=$($r.Code) $($r.Text)"
    }
}
finally {
    if (Test-Path -LiteralPath $tmpRoot) { try { Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue } catch { } }
}
if ($script:fails -gt 0) { Write-Output "$($script:fails) FAIL"; exit 1 }
Write-Output 'ALL PASS'
exit 0
