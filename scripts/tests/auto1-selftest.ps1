<#
.SYNOPSIS
  Self-test of the AUTO1 helper scripts: scripts/new-task.ps1 (section A), scripts/gate-summary.ps1 (section B),
  scripts/close-task.ps1 (section C), scripts/review-pack.ps1 (section D) and scripts/docs-sync.ps1 (section E).
  Works only on a THROWAWAY git repo and throwaway logs under %TEMP% (child processes get a fake USERPROFILE so the
  real briefs dir is never written). Later AUTO1 slices append their own sections below.
  Prints PASS/FAIL per case, ends with ALL PASS (exit 0) or FAILED n (exit 1).
  -Only C runs just section C (close-task.ps1, all cases); -Only Csec just the security-review cases of section C
  (fixes F1-F6 at the end of C, then the SCAN2 scan-range guard cases); -Only Scan just the SCAN2 cases; -Only D runs section D (review-pack.ps1), -Only E section E (docs-sync.ps1);
  -Only F runs section F (close-task.ps1 and the pipeline state file via stato.py, fast, own temp STATO dirs);
  -Only G runs section G (verify.ps1 retries REGISTERED flaky tests once; a stub dotnet.exe on PATH, throwaway roots);
  -Only Enc runs just the console-encoding cases of the Run helper (non-ASCII `log:` path under a UTF-8 and an OEM parent console, fast);
  no -Only runs everything (slow, ~10 min).
#>
param([string]$Only = '')
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$repoRoot = Split-Path $scripts -Parent
$newTask = Join-Path $scripts 'new-task.ps1'
$gateSummary = Join-Path $scripts 'gate-summary.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-auto1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$fakeHome = Join-Path $tmp 'home'

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Runs a script in a child powershell with a fake USERPROFILE; stdout lines and stderr lines are kept apart.
# Built on Process + an explicit argument string: the PowerShell `&` operator silently drops empty-string arguments.
function Quote-Arg([string]$a) {
    if ($a -eq '') { return '""' }
    $s = [regex]::Replace($a, '(\\*)"', '$1$1\"')
    $s = [regex]::Replace($s, '(\\+)\z', '$1$1')
    return '"' + $s + '"'
}
# OEM code page of the machine (what a console-less child powershell writes its stdout in); registry value, not the parent console.
function Get-OemCodePage {
    try { return [int](Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Nls\CodePage' -Name OEMCP -ErrorAction Stop).OEMCP } catch { return [Console]::OutputEncoding.CodePage }
}
# PERMASK1FIX4: close-task refuses a -Repo other than its own repository, so a fixture repo runs a copy of the closer (and the helpers it
# loads from its own directory) in its .claude/ct (.claude/ is in the fixture's info/exclude: the tree stays clean).
function CtIn([string]$repo) {
    $d = Join-Path $repo '.claude/ct'
    $ct = Join-Path $d 'close-task.ps1'
    if (-not (Test-Path -LiteralPath $ct -PathType Leaf)) {
        New-Item -ItemType Directory -Force -Path $d | Out-Null
        foreach ($f in 'close-task.ps1', 'scan-range-guard.ps1', 'publish-main-pr.ps1') { Copy-Item -LiteralPath (Join-Path $scripts $f) -Destination (Join-Path $d $f) -Force }
    }
    return $ct
}
function Run([string]$file,[string[]]$a = @(), [hashtable]$extraEnv = @{}) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = (@('-NoProfile', '-File', $file) + @($a) | ForEach-Object { if ($_ -like '-*' -and $_ -notlike '* *' -and $_ -ne '') { $_ } else { Quote-Arg $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    # The child has no console (CreateNoWindow), so it writes in the OEM code page whatever the parent console uses (chcp 65001 included).
    $childEnc = [Text.Encoding]::GetEncoding((Get-OemCodePage))
    $psi.StandardOutputEncoding = $childEnc
    $psi.StandardErrorEncoding = $childEnc
    $psi.EnvironmentVariables['USERPROFILE'] = $fakeHome
    foreach ($k in $extraEnv.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$extraEnv[$k] }
    $proc = [Diagnostics.Process]::Start($psi)
    $o = $proc.StandardOutput.ReadToEndAsync()
    $e = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(240000)) { try { $proc.Kill() } catch { } ; $code = -999 } else { $code = $proc.ExitCode }
    $out = @($o.Result -split '\r?\n' | Where-Object { $_ -ne '' })
    $err = @($e.Result -split '\r?\n' | Where-Object { $_ -ne '' })
    $proc.Dispose()
    [pscustomobject]@{ Code = $code; Out = $out; Err = $err; Text = (($out + $err) -join "`n") }
}

function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    [pscustomobject]@{ Code = $code; Out = $o }
}

# State of the throwaway repo that a refused call must leave untouched.
function Snapshot([string]$repo) {
    $b = (G $repo @('branch', '--list')).Out -join '|'
    $w = (G $repo @('worktree', 'list', '--porcelain')).Out -join '|'
    $briefs = if (Test-Path -LiteralPath (Join-Path $fakeHome '.claude')) { @(Get-ChildItem -LiteralPath (Join-Path $fakeHome '.claude') -Recurse -Force | ForEach-Object { $_.FullName }) -join '|' } else { '' }
    "$b##$w##$briefs"
}

# SYNC3: -Push publishes through publish-main-pr.ps1, which uses gh when it finds one: the real gh must never be reached by a test
function NoGh([string]$path) {
    return ((($path -split ';') | Where-Object { $_ -and ($_.StartsWith($tmp, [StringComparison]::OrdinalIgnoreCase) -or -not ((Test-Path -LiteralPath (Join-Path $_ 'gh.exe') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.cmd') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.bat') -ErrorAction SilentlyContinue))) }) -join ';')
}
function Write-Fixture([string]$path, [string]$text, [Text.Encoding]$enc = $null) {
    if (-not $enc) { $enc = $utf8 }
    [IO.File]::WriteAllText($path, $text, $enc)
}

$realBriefsDir = Join-Path $env:USERPROFILE '.claude/tools/sessions/briefs'
$realBefore = if (Test-Path -LiteralPath $realBriefsDir) { (@(Get-ChildItem -LiteralPath $realBriefsDir -Force | ForEach-Object { $_.Name }) -join '|') } else { '<none>' }
$realWorktreesBefore = (G $repoRoot @('worktree', 'list', '--porcelain')).Out -join '|'

try {
    New-Item -ItemType Directory -Force -Path $tmp, $fakeHome | Out-Null
    if ($Only -and $Only -cnotin 'C', 'Csec', 'Scan', 'D', 'E', 'F', 'G', 'Enc') { throw "unknown -Only value: $Only (use C, Csec, Scan, D, E, F, G or Enc)" }
    $runG = (-not $Only) -or $Only -eq 'G'
    $runAB = -not $Only
    $runEnc = (-not $Only) -or $Only -eq 'Enc'
    $runC = (-not $Only) -or $Only -eq 'C'
    $runCsec = (-not $Only) -or $Only -in 'C', 'Csec'
    $runScan = $runCsec -or $Only -eq 'Scan'
    $runD = (-not $Only) -or $Only -eq 'D'
    $runE = (-not $Only) -or $Only -eq 'E'
    $runF = (-not $Only) -or $Only -eq 'F'

    if ($runEnc) {
    # ================================================================================================================
    # Run helper, console encoding: the child's stdout is written in ITS console code page (OEM when it has no console), so the
    # capture must not depend on the parent's [Console]::OutputEncoding. Same non-ASCII `log:` path under a UTF-8 and an OEM parent console.
    # ================================================================================================================
    $encDir = Join-Path $tmp ('enc-' + [char]0xF6 + 'x ' + [char]0xFC)
    New-Item -ItemType Directory -Force -Path $encDir | Out-Null
    $encLog = Join-Path $encDir ('l' + [char]0xF6 + 'g ' + [char]0xFC + '.log')
    Write-Fixture $encLog ("===== restore (exit 0)`n===== build (exit 0)`n`nBuild succeeded.`n    0 Warning(s)`n    0 Error(s)`n`n===== test (exit 0)`n`nPassed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 1 s - T.dll (net10.0)`n")
    $savedEnc = [Console]::OutputEncoding
    try {
        foreach ($cp in 65001, (Get-OemCodePage)) {
            $encOk = $true
            try { [Console]::OutputEncoding = [Text.Encoding]::GetEncoding([int]$cp) } catch { $encOk = $false }
            $r = Run $gateSummary @('-Log', $encLog)
            Check "gate-non-ascii-path: parent console cp$cp, exit 0, log line shows the path exactly" ($encOk -and $r.Code -eq 0 -and $r.Out[-1] -ceq "log: $encLog") "setcp=$encOk code=$($r.Code) $($r.Text)"
        }
    } finally { [Console]::OutputEncoding = $savedEnc }
    }

    if ($runAB) {
    # ================================================================================================================
    # Section A: new-task.ps1
    # ================================================================================================================
    $repo = Join-Path $tmp ('r' + [char]0xE9 + 'p-' + [char]0xFC + ' main')   # non-ASCII path with a space (built from char codes: this file has no BOM)
    New-Item -ItemType Directory -Force -Path $repo | Out-Null
    [void](G $repo @('init', '-q', '-b', 'main'))
    [void](G $repo @('config', 'user.name', 'selftest'))
    [void](G $repo @('config', 'user.email', 'selftest@example.invalid'))
    [void](G $repo @('config', 'core.autocrlf', 'false'))
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'docs/process/briefs'), (Join-Path $repo 'scripts'), (Join-Path $repo 'src') | Out-Null
    foreach ($t in 'feature', 'bugfix', 'script', 'panel-ui', 'red-tests') {
        Copy-Item -LiteralPath (Join-Path $repoRoot "docs/process/briefs/$t.md") -Destination (Join-Path $repo "docs/process/briefs/$t.md")
    }
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/process/RECURRING-FINDINGS.md') -Destination (Join-Path $repo 'docs/process/RECURRING-FINDINGS.md')
    foreach ($s in 'lint-brief.ps1', 'context-pack.ps1', 'ref.ps1') { Copy-Item -LiteralPath (Join-Path $scripts $s) -Destination (Join-Path $repo "scripts/$s") -ErrorAction SilentlyContinue }
    Write-Fixture (Join-Path $repo 'src/x.txt') "one`ntwo`nthree`n"
    if (Test-Path -LiteralPath $newTask) { Copy-Item -LiteralPath $newTask -Destination (Join-Path $repo 'scripts/new-task.ps1') }
    [void](G $repo @('add', '-A'))
    [void](G $repo @('commit', '-q', '-m', 'base'))
    [void](G $repo @('branch', 'stale'))                     # a branch that does NOT contain the next main commit
    Write-Fixture (Join-Path $repo 'src/y.txt') "later`n"
    [void](G $repo @('add', '-A'))
    [void](G $repo @('commit', '-q', '-m', 'main moves on'))
    $mainTip = (G $repo @('rev-parse', 'main')).Out | Select-Object -First 1

    $jobs = Join-Path $tmp 'jobs'
    function Job([string]$id) { Join-Path $jobs $id }

    # --- new-ok
    $r = Run $newTask @('-Id', 'T1', '-Slug', 'demo', '-Repo', $repo, '-JobDir', (Job 'T1'))
    Check 'new-ok: exit 0' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    Check 'new-ok: exactly 5 stdout lines' ($r.Out.Count -eq 5) "lines=$($r.Out.Count): $($r.Out -join ' / ')"
    Check 'new-ok: branch task/T1-demo exists' ((G $repo @('rev-parse', '--verify', '--quiet', 'refs/heads/task/T1-demo')).Code -eq 0)
    $wt = Join-Path $repo '.claude/worktrees/demo'
    Check 'new-ok: worktree exists on that branch' ((Test-Path -LiteralPath (Join-Path $wt '.git')) -and (((G $wt @('rev-parse', '--abbrev-ref', 'HEAD')).Out | Select-Object -First 1) -eq 'task/T1-demo'))
    Check 'new-ok: branch starts at local main' ((((G $repo @('rev-parse', 'task/T1-demo')).Out | Select-Object -First 1)) -eq $mainTip)
    $brief = Join-Path (Job 'T1') 'brief.md'
    $bt = if (Test-Path -LiteralPath $brief) { [IO.File]::ReadAllText($brief) } else { '' }
    Check 'new-ok: brief.md exists with Task T1 and worktree path' ($bt -match 'Task: T1' -and $bt.Contains($wt))
    Check 'new-ok: brief has the recurring-findings checklist' ($bt.Contains('A test with the production default options') -and $bt.Contains('Every acceptance criterion has a test that was red first'))
    Check 'new-ok: output order branch/worktree/brief/lint/next' ($r.Out.Count -eq 5 -and $r.Out[0] -like 'branch:*task/T1-demo*' -and $r.Out[1] -like 'worktree:*' -and $r.Out[2] -like 'brief:*' -and $r.Out[3] -like 'lint:*' -and $r.Out[4] -like 'next:*')
    Check 'new-ok: template lint reported as TEMPLATE, not an error' ($r.Out.Count -eq 5 -and $r.Out[3] -eq 'lint: TEMPLATE (fill placeholders, then lint-brief)') "lint line: $($r.Out[3])"
    Check 'new-ok: brief written without BOM and without CR' (($bt.Length -gt 0) -and ($bt[0] -ne [char]0xFEFF) -and -not $bt.Contains("`r"))
    Check 'new-ok: no push or remote (fixture has no remote)' ((G $repo @('remote')).Out.Count -eq 0)

    # --- new-twice (same id: exit 3, nothing changes)
    $snap = Snapshot $repo
    $hash = if (Test-Path -LiteralPath $brief) { (Get-FileHash -LiteralPath $brief -Algorithm SHA256).Hash } else { '<none>' }
    $r = Run $newTask @('-Id', 'T1', '-Slug', 'demo', '-Repo', $repo, '-JobDir', (Job 'T1'))
    Check 'new-twice: exit 3' ($r.Code -eq 3) "code=$($r.Code) $($r.Text)"
    Check 'new-twice: nothing changed' ((Snapshot $repo) -eq $snap -and ($hash -eq $(if (Test-Path -LiteralPath $brief) { (Get-FileHash -LiteralPath $brief -Algorithm SHA256).Hash } else { '<none>' })))
    Check 'new-twice: one-line reason on stderr, stdout empty' ($r.Out.Count -eq 0 -and $r.Err.Count -ge 1)
    $r = Run $newTask @('-Id', 'T1b', '-Slug', 'demo', '-Repo', $repo, '-JobDir', (Job 'T1b'))
    Check 'new-twice: same slug with another id also exits 3 and creates nothing' ($r.Code -eq 3 -and (Snapshot $repo) -eq $snap -and -not (Test-Path -LiteralPath (Job 'T1b'))) "code=$($r.Code)"
    $r = Run $newTask @('-Id', 'T1', '-Slug', 'other', '-Repo', $repo, '-JobDir', (Job 'T1'))
    Check 'new-twice: existing brief.md in the job dir exits 3, no worktree made' ($r.Code -eq 3 -and (Snapshot $repo) -eq $snap -and -not (Test-Path -LiteralPath (Join-Path $repo '.claude/worktrees/other'))) "code=$($r.Code)"

    # --- new-hostile-*: exit 2 and nothing created
    $hostile = [ordered]@{
        'semicolon'  = @('-Id', 'a;b', '-Slug', 'ok')
        'dotdot'     = @('-Id', '..', '-Slug', 'ok')
        'dotdot-mid' = @('-Id', 'a..b', '-Slug', 'ok')
        'space'      = @('-Id', 'a b', '-Slug', 'ok')
        'empty'      = @('-Id', '', '-Slug', 'ok')
        'subshell'   = @('-Id', 'x$(y)', '-Slug', 'ok')
        'long200'    = @('-Id', ('a' * 200), '-Slug', 'ok')
        'nonascii'   = @('-Id', ('id' + [char]0xE9), '-Slug', 'ok')
        'leading-dash' = @('-Id:-x', '-Slug', 'ok')
        'slug-slash' = @('-Id', 'H1', '-Slug', '../evil')
        'slug-backslash' = @('-Id', 'H1', '-Slug', 'a\b')
        'slug-empty' = @('-Id', 'H1', '-Slug', '')
        'slug-reserved' = @('-Id', 'H1', '-Slug', 'nul')
        'slug-dotlock' = @('-Id', 'H1', '-Slug', 'x.lock')
        'newline'    = @('-Id', "a`nb", '-Slug', 'ok')
        'bad-type'   = @('-Id', 'H1', '-Slug', 'ok', '-Type', 'bogus')
        'type-path'  = @('-Id', 'H1', '-Slug', 'ok', '-Type', '../feature')
    }
    $snap = Snapshot $repo
    foreach ($k in $hostile.Keys) {
        $r = Run $newTask (@($hostile[$k]) + @('-Repo', $repo, '-JobDir', (Join-Path $jobs "h-$k")))
        Check "new-hostile-${k}: exit 2, nothing created" ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap -and -not (Test-Path -LiteralPath (Join-Path $jobs "h-$k"))) "code=$($r.Code) $($r.Text)"
    }
    $r = Run $newTask @('-Slug', 'ok', '-Repo', $repo, '-JobDir', (Job 'H2'))
    Check 'new-hostile-missing-id: exit 2' ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap) "code=$($r.Code)"
    $r = Run $newTask @('-Id', 'H3', '-Slug', 'ok', '-Repo', (Join-Path $tmp 'no such dir'), '-JobDir', (Job 'H3'))
    Check 'new-hostile-repo-missing: exit 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath (Job 'H3'))) "code=$($r.Code)"
    $notGit = Join-Path $tmp 'not-git'; New-Item -ItemType Directory -Force -Path $notGit | Out-Null
    $r = Run $newTask @('-Id', 'H4', '-Slug', 'ok', '-Repo', $notGit, '-JobDir', (Job 'H4'))
    Check 'new-hostile-repo-not-git: exit 4, nothing created' ($r.Code -eq 4 -and -not (Test-Path -LiteralPath (Job 'H4'))) "code=$($r.Code)"
    $r = Run $newTask @('-Id', 'H5', '-Slug', 'ok', '-Repo', $repo, '-JobDir', 'relative\dir')
    Check 'new-hostile-jobdir-relative: exit 2' ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap) "code=$($r.Code)"
    $r = Run $newTask @('-Id', 'H6', '-Slug', 'baddrive', '-Repo', $repo, '-JobDir', 'Z:/nonexist/x')
    Check 'new-jobdir-baddrive: exit 2, nothing created' ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap -and -not (Test-Path -LiteralPath (Join-Path $repo '.claude/worktrees/baddrive'))) "code=$($r.Code) $($r.Text)"

    # --- new-nonancestor: main is not an ancestor of the created HEAD (branch made from the stale base)
    $r = Run $newTask @('-Id', 'N1', '-Slug', 'stale', '-Repo', $repo, '-JobDir', (Job 'N1'), '-Base', 'stale')
    Check 'new-nonancestor: exit 4' ($r.Code -eq 4) "code=$($r.Code) $($r.Text)"
    Check 'new-nonancestor: rolled back (no branch, no worktree, no job dir)' (((G $repo @('rev-parse', '--verify', '--quiet', 'refs/heads/task/N1-stale')).Code -ne 0) -and -not (Test-Path -LiteralPath (Join-Path $repo '.claude/worktrees/stale')) -and -not (Test-Path -LiteralPath (Job 'N1'))) (Snapshot $repo)
    $r = Run $newTask @('-Id', 'N2', '-Slug', 'nobase', '-Repo', $repo, '-JobDir', (Job 'N2'), '-Base', 'no-such-ref')
    Check 'new-nonancestor: unknown base ref exits 4 and creates nothing' ($r.Code -eq 4 -and -not (Test-Path -LiteralPath (Job 'N2')) -and -not (Test-Path -LiteralPath (Join-Path $repo '.claude/worktrees/nobase'))) "code=$($r.Code)"

    # --- template abuse: BOM + CRLF + NUL, oversize
    $orig = [IO.File]::ReadAllText((Join-Path $repo 'docs/process/briefs/bugfix.md'))
    $weird = $orig.Replace("`r`n", "`n").Replace("`n", "`r`n").Replace('Task {{ID}}', "Task {{ID}}$([char]0)")
    [IO.File]::WriteAllText((Join-Path $repo 'docs/process/briefs/bugfix.md'), $weird, (New-Object System.Text.UTF8Encoding($true)))
    $r = Run $newTask @('-Id', 'B1', '-Slug', 'bomtpl', '-Type', 'bugfix', '-Repo', $repo, '-JobDir', (Job 'B1'))
    $bt = if (Test-Path -LiteralPath (Join-Path (Job 'B1') 'brief.md')) { [IO.File]::ReadAllBytes((Join-Path (Job 'B1') 'brief.md')) } else { [byte[]]@() }
    $btText = $utf8.GetString($bt)
    Check 'new-bom-crlf-nul: exit 0, 5 lines' ($r.Code -eq 0 -and $r.Out.Count -eq 5) "code=$($r.Code) $($r.Text)"
    Check 'new-bom-crlf-nul: brief has no BOM, no CR, no NUL, id filled' ($bt.Length -gt 3 -and -not ($bt[0] -eq 0xEF -and $bt[1] -eq 0xBB) -and -not $btText.Contains("`r") -and -not $btText.Contains([string][char]0) -and $btText -match 'Task: B1')
    $big = New-Object System.Text.StringBuilder
    [void]$big.Append($orig); [void]$big.Append('x' * (2MB))
    [IO.File]::WriteAllText((Join-Path $repo 'docs/process/briefs/script.md'), $big.ToString(), $utf8)
    $snap = Snapshot $repo
    $r = Run $newTask @('-Id', 'S1', '-Slug', 'bigtpl', '-Type', 'script', '-Repo', $repo, '-JobDir', (Job 'S1'))
    Check 'new-oversize-template: exit 2, nothing created' ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap -and -not (Test-Path -LiteralPath (Job 'S1'))) "code=$($r.Code)"
    Remove-Item -LiteralPath (Join-Path $repo 'docs/process/briefs/red-tests.md')
    $snap = Snapshot $repo
    $r = Run $newTask @('-Id', 'S3', '-Slug', 'notpl2', '-Type', 'red-tests', '-Repo', $repo, '-JobDir', (Job 'S3'))
    Check 'new-missing-template: fails closed with exit 2, nothing created' ($r.Code -eq 2 -and (Snapshot $repo) -eq $snap) "code=$($r.Code)"

    # --- refs are appended through context-pack
    $r = Run $newTask @('-Id', 'R1', '-Slug', 'refs', '-Repo', $repo, '-JobDir', (Job 'R1'), '-Refs', 'src/x.txt,../outside.txt')
    $bt = if (Test-Path -LiteralPath (Join-Path (Job 'R1') 'brief.md')) { [IO.File]::ReadAllText((Join-Path (Job 'R1') 'brief.md')) } else { '' }
    Check 'new-refs: exit 0 and context-pack ranges appended (outside path rejected, not fatal)' ($r.Code -eq 0 -and $r.Out.Count -eq 5 -and $bt.Contains('src/x.txt:1-3') -and $bt.Contains('REJECTED')) "code=$($r.Code) $($r.Text)"

    # --- new-default: production default invocation, no optional args (script lives in the fixture repo, fake USERPROFILE)
    $r = Run (Join-Path $repo 'scripts/new-task.ps1') @('-Id', 'D1', '-Slug', 'dflt')
    $defBrief = Join-Path $fakeHome '.claude/tools/sessions/briefs/D1/brief.md'
    Check 'new-default: exit 0, 5 lines' ($r.Code -eq 0 -and $r.Out.Count -eq 5) "code=$($r.Code) $($r.Text)"
    Check 'new-default: worktree under the repo of the script, brief under the default job dir' ((Test-Path -LiteralPath (Join-Path $repo '.claude/worktrees/dflt/.git')) -and (Test-Path -LiteralPath $defBrief)) $r.Text
    Check 'new-default: type defaults to feature' ((Test-Path -LiteralPath $defBrief) -and ([IO.File]::ReadAllText($defBrief) -match 'Task: D1' -and [IO.File]::ReadAllText($defBrief) -match 'Obiettivo: \{\{OBIETTIVO\}\}'))
    Check 'new-default: next line names lint-brief' ($r.Out.Count -eq 5 -and $r.Out[4] -like '*lint-brief*')

    # ================================================================================================================
    # Section B: gate-summary.ps1
    # ================================================================================================================
    $logs = Join-Path $tmp 'logs'; New-Item -ItemType Directory -Force -Path $logs | Out-Null
    $buildOk = "===== restore (exit 0)`n===== build (exit 0)`n`nBuild succeeded.`n    0 Warning(s)`n    0 Error(s)`n`n"
    $testHead = "===== test (exit 1)`nTest run for C:\x\Tests.dll (.NETCoreApp,Version=v10.0)`nA total of 1 test files matched the specified pattern.`n"
    $trailer = "===== build-server shutdown (exit 0)`nShutting down MSBuild server...`n"
    function FailBlock([string]$n, [string]$msg, [string]$loc) {
        "[xUnit.net 00:00:01.00]     $n [FAIL]`n  Failed $n [3 s]`n  Error Message:`n   $msg`n  Stack Trace:`n     at Foo.Bar() in ${loc}`n   at Baz()`n"
    }
    $passedSummary = "Passed!  - Failed:     0, Passed:  7578, Skipped:    29, Total:  7607, Duration: 16 m 1 s - Ryzhuk.Assistant.Tests.dll (net10.0)`nResults File: $logs\ryzhuk-verify-1.trx`n"

    $f = Join-Path $logs 'passed.log'
    Write-Fixture $f ($buildOk + "===== test (exit 0)`n`n" + $passedSummary + $trailer)
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-passed: exit 0' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    Check 'gate-passed: lines build/tests/log' ($r.Out -contains 'build: ok' -and ($r.Out | Where-Object { $_ -eq 'tests: Passed! Failed: 0, Passed: 7578, Skipped: 29' }).Count -eq 1 -and $r.Out[-1] -eq "log: $f") ($r.Out -join ' / ')
    Check 'gate-passed: at most 10 lines' ($r.Out.Count -le 10)

    $f = Join-Path $logs 'failed2.log'
    Write-Fixture $f ($buildOk + $testHead + (FailBlock 'A.B.First_test' 'Assert.Equal() Failure: Expected 1, Actual 2' 'C:\src\Foo.cs:line 12') + (FailBlock 'A.B.Second_test' 'System.IO.FileNotFoundException : Could not find file' 'C:\src\Bar.cs:line 99') + "`nFailed!  - Failed:     2, Passed:     8, Skipped:     0, Total:    10, Duration: 3 s - T.dll (net10.0)`n" + $trailer)
    $r = Run $gateSummary @('-Log', $f)
    $fl = @($r.Out | Where-Object { $_ -like 'FAILED *' })
    Check 'gate-failed2: exit 1' ($r.Code -eq 1) "code=$($r.Code) $($r.Text)"
    Check 'gate-failed2: two FAILED lines with name | message | file:line' ($fl.Count -eq 2 -and $fl[0] -eq 'FAILED A.B.First_test | Assert.Equal() Failure: Expected 1, Actual 2 | C:\src\Foo.cs:line 12' -and $fl[1] -like 'FAILED A.B.Second_test | System.IO.FileNotFoundException*| C:\src\Bar.cs:line 99') ($r.Out -join ' / ')
    Check 'gate-failed2: tests line shows Failed!' ($r.Out -contains 'tests: Failed! Failed: 2, Passed: 8, Skipped: 0')

    $f = Join-Path $logs 'failed7.log'
    $body = ''; 1..7 | ForEach-Object { $body += FailBlock "A.T$_" "boom $_" "C:\s\F$_.cs:line $_" }
    Write-Fixture $f ($buildOk + $testHead + $body + "Failed!  - Failed:     7, Passed:     3, Skipped:     0, Total:    10, Duration: 3 s - T.dll (net10.0)`n")
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-failed7: exit 1, 5 FAILED lines then +2 more, at most 10 lines' ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -like 'FAILED *' }).Count -eq 5 -and ($r.Out -contains '+2 more') -and $r.Out.Count -le 10) ($r.Out -join ' / ')

    $f = Join-Path $logs 'noloc.log'
    Write-Fixture $f ($buildOk + $testHead + "  Failed A.NoStack [1 s]`n  Error Message:`n`n   first real line`n   second line`n`nFailed!  - Failed:     1, Passed:     0, Skipped:     0, Total:     1, Duration: 1 s - T.dll (net10.0)`n")
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-failed-no-location: FAILED line without third field, first non-empty message line' ($r.Code -eq 1 -and ($r.Out -contains 'FAILED A.NoStack | first real line')) ($r.Out -join ' / ')

    $f = Join-Path $logs 'truncated.log'
    Write-Fixture $f ($buildOk + $testHead + "  Passed A.B.One [1 ms]`n  Passed A.B.Two [1 ms]`n   Assert: Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1`n")
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-truncated: exit 2 with NO SUMMARY (an indented quote of a summary is not a summary)' ($r.Code -eq 2 -and ($r.Out -contains 'NO SUMMARY')) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'empty.log'; Write-Fixture $f ''
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-empty: exit 2 NO SUMMARY' ($r.Code -eq 2 -and ($r.Out -contains 'NO SUMMARY')) "code=$($r.Code)"
    $r = Run $gateSummary @('-Log', (Join-Path $logs 'missing.log'))
    Check 'gate-missing: exit 2' ($r.Code -eq 2 -and ($r.Out + $r.Err).Count -ge 1) "code=$($r.Code)"
    $r = Run $gateSummary @('-Log', $logs)
    Check 'gate-directory-as-log: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $r = Run $gateSummary @('-Log', '')
    Check 'gate-empty-argument: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $r = Run $gateSummary @()
    Check 'gate-no-argument: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $r = Run $gateSummary @('-Log', (Join-Path $logs '*.log'))
    Check 'gate-wildcard-path: treated literally, exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    foreach ($badTop in 'abc', '-1', '1000', '1.5') {
        $r = Run $gateSummary @('-Log', (Join-Path $logs 'passed.log'), "-Top:$badTop")
        Check "gate-bad-top-'${badTop}': exit 2" ($r.Code -eq 2) "code=$($r.Code)"
    }

    $f = Join-Path $logs 'skip.log'
    Write-Fixture $f "GATE SKIP: tree 0123abcd already gated`n"
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-skip: exit 0 with tests: GATE SKIP tree <hash>' ($r.Code -eq 0 -and ($r.Out -contains 'tests: GATE SKIP tree 0123abcd')) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'skip-docs.log'
    Write-Fixture $f "GATE SKIP: only docs changed since gated tree 99ffee (3 files)`n"
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-skip-docs-only: exit 0 with the gated tree hash' ($r.Code -eq 0 -and ($r.Out -contains 'tests: GATE SKIP tree 99ffee')) "code=$($r.Code) $($r.Text)"

    $f = Join-Path $logs 'buildfail.log'
    Write-Fixture $f "===== restore (exit 0)`n===== build (exit 1)`nProgram.cs(10,5): error CS1002: ; expected [C:\x\a.csproj]`nBuild FAILED.`n    1 Error(s)`n===== build-server shutdown (exit 0)`n"
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-build-fail: exit 1, build: FAIL with the first error, no test summary' ($r.Code -eq 1 -and ($r.Out | Where-Object { $_ -like 'build: FAIL*CS1002*' }).Count -eq 1) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'buildfail2.log'
    Write-Fixture $f "===== build (exit 1)`n===== test (exit 0)`n`nPassed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 1 s - T.dll (net10.0)`n"
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-build-fail-beats-passed: exit 1' ($r.Code -eq 1) "code=$($r.Code)"
    $f = Join-Path $logs 'test-error-text.log'
    Write-Fixture $f ("===== build (exit 0)`n===== test (exit 0)`n  Passed A [1 ms]`nerror CS1002: quoted by a test`n`n" + $passedSummary)
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-build-error-text-inside-test-section: not a build failure' ($r.Code -eq 0 -and $r.Out -contains 'build: ok') "code=$($r.Code) $($r.Text)"

    $f = Join-Path $logs 'test-exit-nonzero.log'
    Write-Fixture $f ("===== build (exit 0)`n===== test (exit 1)`n`nPassed!  - Failed:     0, Passed:     5, Skipped:     0, Total:     5, Duration: 1 s - T.dll (net10.0)`nTest host process crashed`n" + $trailer)
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-test-exit-nonzero: exit 1 and tests: FAIL (test exit 1)' ($r.Code -eq 1 -and ($r.Out -contains 'tests: FAIL (test exit 1)') -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'test-exit-zero.log'
    Write-Fixture $f ("===== build (exit 0)`n===== test (exit 0)`n`n" + $passedSummary + $trailer)
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-test-exit-zero-stays-green: exit 0, no FAIL line' ($r.Code -eq 0 -and -not ($r.Out | Where-Object { $_ -clike '*FAIL*' })) "code=$($r.Code) $($r.Text)"

    # encodings and size
    $passText = $buildOk + "===== test (exit 0)`n`n" + $passedSummary
    $f = Join-Path $logs 'crlf.log'; Write-Fixture $f ($passText.Replace("`n", "`r`n"))
    $r = Run $gateSummary @('-Log', $f); Check 'gate-crlf: exit 0' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'bom.log'; Write-Fixture $f $passText (New-Object System.Text.UTF8Encoding($true))
    $r = Run $gateSummary @('-Log', $f); Check 'gate-bom: exit 0' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'nulbytes.log'; Write-Fixture $f ($passText.Replace('Passed!', "Pa$([char]0)ssed!").Replace('Build succeeded.', "Bu$([char]0)ild succeeded.") + "$([char]0)$([char]0)`n")
    $r = Run $gateSummary @('-Log', $f); Check 'gate-nul: NULs inside lines are dropped, exit 0' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'utf16.log'; Write-Fixture $f $passText ([Text.Encoding]::Unicode)
    $r = Run $gateSummary @('-Log', $f); Check 'gate-utf16-bom: exit 0' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $nonAscii = Join-Path $logs ('l' + [char]0xF6 + 'g ' + [char]0xFC + '.log'); Write-Fixture $nonAscii ($passText + "`n")
    $r = Run $gateSummary @('-Log', $nonAscii); Check 'gate-non-ascii-path: exit 0, log line shows the path' ($r.Code -eq 0 -and $r.Out[-1] -eq "log: $nonAscii") "code=$($r.Code) $($r.Text)"
    $f = Join-Path $logs 'longline.log'
    $sb = New-Object System.Text.StringBuilder; [void]$sb.Append($buildOk); [void]$sb.Append('x' * 1500000); [void]$sb.Append("`n"); [void]$sb.Append("  Failed " + ('N' * 5000) + " [1 s]`n  Error Message:`n   " + ('m' * 5000) + "`n"); [void]$sb.Append("Failed!  - Failed:     1, Passed:     0, Skipped:     0, Total:     1, Duration: 1 s - T.dll (net10.0)`n")
    Write-Fixture $f $sb.ToString()
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-very-long-line: exit 1, output <=10 lines, each line capped' ($r.Code -eq 1 -and $r.Out.Count -le 10 -and (@($r.Out | Where-Object { $_.Length -gt 400 }).Count -eq 0)) "code=$($r.Code) maxlen=$(($r.Out | ForEach-Object { $_.Length } | Measure-Object -Maximum).Maximum)"
    $f = Join-Path $logs 'big.log'
    $fs = [IO.File]::Create($f)
    try {
        $w = New-Object IO.StreamWriter($fs, $utf8)
        $w.Write($buildOk + "===== test (exit 0)`n")
        $chunk = ("  Passed Some.Namespace.Test_name_with_text [1 ms]`r`n" * 1000)
        for ($i = 0; $i -lt 200; $i++) { $w.Write($chunk) }   # about 10 MB
        $w.Write($passedSummary)
        $w.Flush()
    }
    finally { $fs.Dispose() }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = Run $gateSummary @('-Log', $f)
    $sw.Stop()
    Check 'gate-10mb: exit 0, <=10 lines' ((Get-Item -LiteralPath $f).Length -gt 9MB -and $r.Code -eq 0 -and $r.Out.Count -le 10) "size=$((Get-Item -LiteralPath $f).Length) code=$($r.Code) $($r.Text)"
    Check 'gate-10mb: finishes within 60 s' ($sw.Elapsed.TotalSeconds -lt 60) "seconds=$([int]$sw.Elapsed.TotalSeconds)"

    # slowest tests: from a SLOWEST block in the log, or from the trx next to the log; never from elsewhere
    $f = Join-Path $logs 'slow.log'
    Write-Fixture $f ($buildOk + "===== test (exit 0)`n`n" + $passedSummary + "SLOWEST 10:`n     12.5s Slow.One`n      9.0s Slow.Two`n      1.0s Slow.Three`n")
    $r = Run $gateSummary @('-Log', $f, '-Top', '2')
    Check 'gate-slowest-block: exit 0, exactly 2 slowest lines' ($r.Code -eq 0 -and @($r.Out | Where-Object { $_ -match 's Slow\.' }).Count -eq 2) ($r.Out -join ' / ')
    $r = Run $gateSummary @('-Log', $f, '-Top', '0')
    Check 'gate-top-zero: no slowest lines' ($r.Code -eq 0 -and @($r.Out | Where-Object { $_ -match 's Slow\.' }).Count -eq 0) ($r.Out -join ' / ')
    $trx = Join-Path $logs 'ryzhuk-verify-1.trx'
    Write-Fixture $trx ('<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>' +
        '<UnitTestResult testName="Ryzhuk.Assistant.Tests.Fast.A" duration="00:00:00.0100000" />' +
        '<UnitTestResult testName="Ryzhuk.Assistant.Tests.Slow.B" duration="00:00:07.5000000" />' +
        '<UnitTestResult testName="Ryzhuk.Assistant.Tests.Mid.C" duration="00:00:02.0000000" />' +
        '</Results></TestRun>')
    $f = Join-Path $logs 'withtrx.log'
    Write-Fixture $f ($buildOk + "===== test (exit 0)`n`n" + $passedSummary)
    $r = Run $gateSummary @('-Log', $f, '-Top', '2')
    $sl = @($r.Out | Where-Object { $_ -match '^\s+\d' })
    Check 'gate-slowest-trx: two slowest from the trx next to the log, slowest first' ($r.Code -eq 0 -and $sl.Count -eq 2 -and $sl[0] -like '*Slow.B*' -and $sl[1] -like '*Mid.C*') ($r.Out -join ' / ')
    $other = Join-Path $tmp 'elsewhere'; New-Item -ItemType Directory -Force -Path $other | Out-Null
    Copy-Item -LiteralPath $trx -Destination (Join-Path $other 'x.trx')
    $f = Join-Path $logs 'foreigntrx.log'
    Write-Fixture $f ($buildOk + "===== test (exit 0)`n`n" + $passedSummary.Replace("$logs\ryzhuk-verify-1.trx", (Join-Path $other 'x.trx')))
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-trx-outside-log-dir: ignored' ($r.Code -eq 0 -and @($r.Out | Where-Object { $_ -match '^\s+\d' }).Count -eq 0) ($r.Out -join ' / ')
    Write-Fixture $trx '<?xml version="1.0"?><!DOCTYPE x [<!ENTITY a "b">]><TestRun>&a;</TestRun>'
    $f = Join-Path $logs 'withtrx.log'
    $r = Run $gateSummary @('-Log', $f)
    Check 'gate-trx-hostile-xml: DTD refused, still exit 0 and <=10 lines' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"

    # production default invocation: only -Log; and against the newest real gate log (read-only)
    $r = Run $gateSummary @('-Log', (Join-Path $logs 'passed.log'))
    Check 'gate-default: only -Log given, exit 0' ($r.Code -eq 0 -and $r.Out.Count -le 10) "code=$($r.Code) $($r.Text)"
    $real = Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter 'ryzhuk-verify-*.log' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($real) {
        $r = Run $gateSummary @('-Log', $real.FullName)
        Check 'gate-default-real-log: exit 0/1/2 with at most 10 lines + log line' (($r.Code -in 0, 1, 2) -and $r.Out.Count -le 20 -and (($r.Out | Where-Object { $_ -like 'log: *' }).Count -eq 1 -or $r.Code -eq 2)) "code=$($r.Code) $($r.Text)"
    }
    else { Check 'gate-default-real-log: skipped, no real log in %TEMP%' $true }

    }   # end of $runAB (sections A and B)

    # ================================================================================================================
    # Section C: close-task.ps1 (throwaway main checkout + worktree + stub verify/status/gitleaks + temp ledger)
    # ================================================================================================================
    $closeTask = Join-Path $scripts 'close-task.ps1'
    # The fake HOME needs the sessions dir: close-task writes its default audit record (close-task.log) there; without it
    # the audit write fails and a stray `WARN audit record not written` line follows the STOP line the cases look at.
    New-Item -ItemType Directory -Force -Path (Join-Path $fakeHome '.claude/tools/sessions') | Out-Null
    $realLedgerEntry = Join-Path $env:USERPROFILE '.claude/tools/sessions/ledger-entry.py'
    $realLedgerLint = Join-Path $env:USERPROFILE '.claude/tools/sessions/ledger-lint.py'
    $realSessionsLog = Join-Path $env:USERPROFILE '.claude/tools/sessions/close-task.log'
    $realLedgerPath = Join-Path $env:USERPROFILE '.claude/tools/sessions/ledger.md'
    $realLogBefore = if (Test-Path -LiteralPath $realSessionsLog) { (Get-Item -LiteralPath $realSessionsLog).Length } else { -1 }
    $realLedgerBefore = if (Test-Path -LiteralPath $realLedgerPath) { (Get-FileHash -LiteralPath $realLedgerPath -Algorithm SHA256).Hash } else { '<none>' }
    $gitDir = Split-Path (Get-Command git -CommandType Application | Select-Object -First 1).Source -Parent
    $pyDir = Split-Path (Get-Command python -CommandType Application | Select-Object -First 1).Source -Parent
    $psDir = Split-Path (Get-Command powershell -CommandType Application | Select-Object -First 1).Source -Parent
    $realGitleaks = Get-Command gitleaks -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $e9 = [string][char]0xE9; $u9 = [string][char]0xFC

    $stubVerify = @(
        'param([switch]$SkipIfGated, [string]$Stage = ''all'', [string]$Filter = '''', [switch]$NoRestore)',
        '$mode = $env:CLOSE_STUB_MODE; $dir = $env:CLOSE_STUB_LOGDIR',
        'Add-Content -LiteralPath (Join-Path $dir ''verify.calls'') -Value ("Stage=$Stage SkipIfGated=$SkipIfGated NoRestore=$NoRestore Filter=$Filter")',
        'if ($env:CLOSE_STUB_STATEFILE -and (Test-Path -LiteralPath $env:CLOSE_STUB_STATEFILE)) { try { Add-Content -LiteralPath (Join-Path $dir ''verify.states'') -Value ((Get-Content -Raw -LiteralPath $env:CLOSE_STUB_STATEFILE | ConvertFrom-Json).task.CT1.stato) } catch { Add-Content -LiteralPath (Join-Path $dir ''verify.states'') -Value ''unreadable'' } }',
        'if ($mode -eq ''redfast'') { if ($Stage -eq ''fast'') { $mode = ''red'' } else { $mode = ''green'' } }',
        'Set-Content -LiteralPath (Join-Path $dir ''verify.ran'') -Value $mode',
        '$log = Join-Path $dir (''ryzhuk-verify-stub-'' + [Guid]::NewGuid().ToString(''N'').Substring(0, 6) + ''.log'')',
        'if ($mode -eq ''red'') { Set-Content -LiteralPath $log -Value ''Failed!  - Failed:     2, Passed:     8, Skipped:     0, Total:    10''; Write-Output "Full log: $log"; exit 1 }',
        'if ($mode -eq ''nopassed'') { Set-Content -LiteralPath $log -Value ''build ok''; Write-Output "Full log: $log"; exit 0 }',
        'if ($mode -eq ''nolog'') { Write-Output ''nothing useful''; exit 0 }',
        'if ($mode -eq ''skip'') {',
        '  $root = Split-Path $PSScriptRoot -Parent',
        '  $common = @(& git -C $root rev-parse --path-format=absolute --git-common-dir)[0]',
        '  $tree = @(& git -C $root rev-parse ''HEAD^{tree}'')[0]',
        '  Add-Content -LiteralPath (Join-Path $common ''ryzhuk-gated-trees'') -Value $tree',
        '  Write-Output "GATE SKIP: tree $tree already gated"; exit 0 }',
        'if ($mode -eq ''skipcheck'' -or $mode -eq ''skipdocs'') {',
        '  $root = Split-Path $PSScriptRoot -Parent',
        '  $common = @(& git -C $root rev-parse --path-format=absolute --git-common-dir)[0]',
        '  $tree = @(& git -C $root rev-parse ''HEAD^{tree}'')[0]',
        '  $gf = Join-Path $common ''ryzhuk-gated-trees''',
        '  if ($mode -eq ''skipdocs'') { Write-Output "GATE SKIP: only docs changed since gated tree $($env:CLOSE_STUB_DOCSTREE) (1 files)"; exit 0 }',
        '  if ((Test-Path -LiteralPath $gf) -and (@(Get-Content -LiteralPath $gf) -contains $tree)) { Write-Output "GATE SKIP: tree $tree already gated"; exit 0 }',
        '  Write-Output ''the real gate would run here''; exit 1 }',
        'if ($mode -eq ''sleep'') { Set-Content -LiteralPath (Join-Path $dir ''verify.started'') -Value ''x''; Start-Sleep -Seconds 60 }',
        'Set-Content -LiteralPath $log -Value ''Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10''',
        'Write-Output "Full log: $log"',
        'exit 0') -join "`n"
    $stubStatus = @(
        'if ($args -contains ''-Check'') { Set-Content -LiteralPath (Join-Path $env:CLOSE_STUB_LOGDIR ''status.checked'') -Value $PSScriptRoot; if ($env:CLOSE_STUB_STATUS_STALE) { Write-Output ''STATUS STALE: NEXT.md''; exit 1 }; exit 0 }',
        'Set-Content -LiteralPath (Join-Path $env:CLOSE_STUB_LOGDIR ''status.ran'') -Value ''x''',
        'if ($env:CLOSE_STUB_STATUS_DIRTY) { Add-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) ''a.txt'') -Value ''rewritten by status'' }',
        'exit 0') -join "`n"
    $stubGlPs1 = @(
        '$log = $env:STUB_GL_LOG; $cnt = $log + ''.count''; $n = 1',
        'if (Test-Path -LiteralPath $cnt) { $n = [int](Get-Content -LiteralPath $cnt) + 1 }',
        'Set-Content -LiteralPath $cnt -Value $n',
        'Add-Content -LiteralPath $log -Value ("CALL $n ARGS: " + ($args -join '' ''))',
        'for ($i = 0; $i -lt $args.Count; $i++) { if ($args[$i] -eq ''--config'') { Add-Content -LiteralPath $log -Value (''CONFIG: '' + ((Get-Content -Raw -LiteralPath $args[$i + 1]) -replace ''\s+'', '' '')) } }',
        '$from = 0; if ($env:STUB_GL_FAIL_FROM) { $from = [int]$env:STUB_GL_FAIL_FROM }',
        'if ($from -gt 0 -and $n -ge $from) { Write-Output ''Finding: fake''; exit 1 }',
        '$src = $null; $range = $null',
        'for ($i = 0; $i -lt $args.Count; $i++) { if ($args[$i] -eq ''--source'') { $src = $args[$i + 1] }; if ($args[$i] -like ''--log-opts=*'') { $range = $args[$i].Substring(11) } }',
        'if ($env:STUB_GL_LEAK_SHA -and $src -and $range) { $revs = @(& git -C $src rev-list $range 2>$null); if ($revs -contains $env:STUB_GL_LEAK_SHA) { Write-Output ''Finding: leak inside the scanned range''; exit 1 } }',
        'exit 0') -join "`n"
    $stubGlCmd = "@echo off`r`npowershell -NoProfile -File `"%~dp0gl-stub.ps1`" %*`r`nexit /b %ERRORLEVEL%`r`n"
    $stubTokenReport = @(
        'import os, sys',
        'open(os.environ["STUB_TR_LOG"], "a").write(" ".join(sys.argv[1:]) + "\n")',
        'if os.environ.get("STUB_TR_FAIL"):',
        '    print("boom"); sys.exit(1)',
        'print("TOTAL input-eq 1.23M | coordinator 0.50M (12 turns, peak 40k) | subagents 0.73M (2)")',
        'print("api_key=SECRETTOKENVALUE123456 should never reach the ledger")') -join "`n"

    # stato.py (the real one, from the real profile) against a THROWAWAY data dir: RYZHUK_STATO_DIR is set for this call only
    $realStato = Join-Path $env:USERPROFILE '.claude/tools/sessions/stato.py'
    function StatoCli([string]$dir, [string[]]$a) {
        $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $old = $env:RYZHUK_STATO_DIR; $env:RYZHUK_STATO_DIR = $dir
        try { $o = @(& python -I $realStato @a 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
        finally { $env:RYZHUK_STATO_DIR = $old; $ErrorActionPreference = $p }
        [pscustomobject]@{ Code = $code; Out = $o }
    }
    function StatoGet([string]$dir, [string]$id) {
        $g = StatoCli $dir @('get', $id)
        if ($g.Code -ne 0) { return $null }
        return (($g.Out -join "`n") | ConvertFrom-Json)
    }
    function New-CloseFixture([string]$name, [string]$repoDirName = 'repo', [string]$wtName = 'wt', [switch]$NoBranch, [hashtable]$BranchFiles = @{ 'c.txt' = "c`n" }) {
        $root = Join-Path $tmp "c-$name"
        $fx = @{ Root = $root; Repo = (Join-Path $root $repoDirName); Ledger = (Join-Path $root 'ledger.md'); Chain = (Join-Path $root 'CHAIN.txt')
            Audit = (Join-Path $root 'close-task.log'); Review = (Join-Path $root 'review.md'); LogDir = (Join-Path $root 'logs')
            StatoDir = (Join-Path $root 'stato'); GlDir = (Join-Path $root 'glstub'); GlLog = (Join-Path $root 'gl.log'); TrLog = (Join-Path $root 'tr.log'); TrStub = (Join-Path $root 'tr-stub.py'); Wt = $null; Remote = (Join-Path $root 'remote.git') }
        New-Item -ItemType Directory -Force -Path $fx.Repo, $fx.LogDir, $fx.GlDir, (Join-Path $fx.Repo 'scripts') | Out-Null
        [void](G $fx.Repo @('init', '-q', '-b', 'main'))
        [void](G $fx.Repo @('config', 'user.name', 'selftest'))
        [void](G $fx.Repo @('config', 'user.email', 'selftest@example.invalid'))
        [void](G $fx.Repo @('config', 'core.autocrlf', 'false'))
        Add-Content -LiteralPath (Join-Path $fx.Repo '.git/info/exclude') -Value '.claude/'
        Write-Fixture (Join-Path $fx.Repo 'a.txt') "a`n"
        Write-Fixture (Join-Path $fx.Repo '.gitleaks.toml') "# MAIN-CONFIG`n[extend]`nuseDefault = true`n"
        Write-Fixture (Join-Path $fx.Repo 'scripts/verify.ps1') $stubVerify
        Write-Fixture (Join-Path $fx.Repo 'scripts/status.ps1') $stubStatus
        Copy-Item -LiteralPath $gateSummary -Destination (Join-Path $fx.Repo 'scripts/gate-summary.ps1')
        [void](G $fx.Repo @('add', '-A'))
        [void](G $fx.Repo @('commit', '-q', '-m', 'base'))
        Write-Fixture $fx.Ledger "# Ledger`n"
        Write-Fixture $fx.Chain "# chain`nCT1.md CT1`nNEXT1.md NEXT1`n"
        Write-Fixture $fx.Review "APPROVED: no blocking findings in the diff.`n"
        Write-Fixture (Join-Path $fx.GlDir 'gl-stub.ps1') $stubGlPs1
        [IO.File]::WriteAllText((Join-Path $fx.GlDir 'gitleaks.cmd'), $stubGlCmd, (New-Object Text.ASCIIEncoding))
        Write-Fixture $fx.TrStub $stubTokenReport
        [void](StatoCli $fx.StatoDir @('init'))
        if (-not $NoBranch) {
            $fx.Wt = Join-Path $fx.Repo ".claude/worktrees/$wtName"
            [void](G $fx.Repo @('worktree', 'add', '-q', '-b', 'task/CT1-demo', $fx.Wt))
            foreach ($bf in $BranchFiles.Keys) { New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $fx.Wt $bf)) | Out-Null; Write-Fixture (Join-Path $fx.Wt $bf) $BranchFiles[$bf] }
            [void](G $fx.Wt @('add', '-A'))
            [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'task work'))
        }
        return $fx
    }
    function CHead($fx) { ((G $fx.Repo @('rev-parse', 'HEAD')).Out | Select-Object -First 1) }
    function CSnap($fx) {
        $refs = ((G $fx.Repo @('for-each-ref', '--format=%(refname) %(objectname)')).Out | Where-Object { $_ -notlike 'refs/remotes/*' }) -join '|'
        $w = (G $fx.Repo @('worktree', 'list', '--porcelain')).Out -join '|'
        $st = (G $fx.Repo @('status', '--porcelain', '--untracked-files=all')).Out -join '|'
        $mh = if (Test-Path -LiteralPath (Join-Path $fx.Repo '.git/MERGE_HEAD')) { 'MERGING' } else { 'idle' }
        $led = if (Test-Path -LiteralPath $fx.Ledger) { (Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash } else { '<none>' }
        "$refs##$w##$st##$mh##$led"
    }
    function CEnv($fx, [hashtable]$over = @{}) {
        # RYZHUK_SELFTEST=1: the close-task.ps1 seam (HARDEN1) that accepts stub tools under %TEMP%; cases of the HARDEN1 block override it to ''
    $e = @{ RYZHUK_SELFTEST = '1'; PATH = ($fx.GlDir + ';' + $env:PATH); CLOSE_STUB_MODE = 'green'; CLOSE_STUB_LOGDIR = $fx.LogDir; STUB_GL_LOG = $fx.GlLog; STUB_TR_LOG = $fx.TrLog }
        foreach ($k in $over.Keys) { $e[$k] = $over[$k] }
        $e['PATH'] = NoGh ([string]$e['PATH'])
        return $e
    }
    # $std = the arguments every case shares (paths of the throwaway fixture); the case adds -Id/-Reviews/... itself.
    function CRun($fx, [string[]]$a, [hashtable]$over = @{}) {
        $std = @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $realLedgerEntry, '-Stato', $realStato, '-StatoDir', $fx.StatoDir)
        Run (CtIn $fx.Repo) ($std + $a) (CEnv $fx $over)
    }
    function CIds($fx) { @('-Id', 'CT1', '-Reviews', $fx.Review) }
    function Last([object]$r) { $r.Out | Select-Object -Last 1 }
    # a refused call: exit code, STOP line with that code, nothing changed
    function CheckRefusal([string]$name, $fx, $r, [int]$code, [string]$before, [string]$pattern = '') {
        $okLine = ($r.Out.Count -ge 1) -and (@($r.Out | Where-Object { $_ -match "^STOP $code " }).Count -eq 1) -and ($pattern -eq '' -or $r.Text -match $pattern)
        Check "${name}: exit $code, one STOP $code line, nothing changed" ($r.Code -eq $code -and $okLine -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"
    }

    if ($runC) {
    # --- close-green (non-ASCII + space path, secret in the title, config of main used by the scan, status ran)
    $fx = New-CloseFixture 'green' ("r${e9}po ${u9}") ("wt-${u9}")
    $mainBefore = CHead $fx
    $branchTip = ((G $fx.Repo @('rev-parse', 'task/CT1-demo')).Out | Select-Object -First 1)
    $r = CRun $fx ((CIds $fx) + @('-Title', 'demo close token=ZZSECRETVALUE99 end'))
    Write-Output (Last $r)
    $parents = ((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' '
    $ledgerText = [IO.File]::ReadAllText($fx.Ledger)
    $auditText = if (Test-Path -LiteralPath $fx.Audit) { [IO.File]::ReadAllText($fx.Audit) } else { '' }
    $glText = if (Test-Path -LiteralPath $fx.GlLog) { [IO.File]::ReadAllText($fx.GlLog) } else { '' }
    Check 'close-green: exit 0, last line CLOSED <Id> merge <hash> gate <log>, at most 10 lines' ($r.Code -eq 0 -and $r.Out.Count -le 10 -and (Last $r) -match '^CLOSED CT1 merge [0-9a-f]{7,} gate .+ryzhuk-verify-stub-.+\.log$') "code=$($r.Code) $($r.Text)"
    Check 'close-green: HEAD is a --no-ff merge of the task branch tip' ($parents.Count -eq 3 -and $parents[1] -eq $mainBefore -and $parents[2] -eq $branchTip) ($parents -join ',')
    Check 'close-green: branch and worktree removed, status.ps1 ran' (((G $fx.Repo @('branch', '--list', 'task/CT1-demo')).Out.Count -eq 0) -and -not (Test-Path -LiteralPath $fx.Wt) -and (Test-Path -LiteralPath (Join-Path $fx.LogDir 'status.ran')))
    $oldTmp = $env:TEMP; $oldTmp2 = $env:TMP
    $env:TEMP = $fx.LogDir; $env:TMP = $fx.LogDir      # ledger-lint looks for the cited ryzhuk-verify-*.log in the temp dir
    try { $lint = & python $realLedgerLint --ledger $fx.Ledger --repo $fx.Repo --last 2>&1 | ForEach-Object { "$_" } }
    finally { $env:TEMP = $oldTmp; $env:TMP = $oldTmp2 }
    Check 'close-green: ledger section appended, lint valid, next = first unmerged chain entry' ($ledgerText -match '(?m)^## \d{4}-\d{2}-\d{2} CT1 merged - ' -and $ledgerText -match '- next: ~/.claude/tools/sessions/handoffs/NEXT1.md' -and (($lint -join ' ') -match 'LEDGER OK')) (($lint -join ' ') + $ledgerText)
    Check 'close-green: not pushed line, no push without -Push' ($r.Text -match '(?m)^not pushed' )
    $mergeMsg = ((G $fx.Repo @('log', '-1', '--format=%B')).Out -join ' ')
    Check 'close-green: secret from the title is absent from output, merge message, ledger and audit' (($r.Text + $mergeMsg + $ledgerText + $auditText) -notmatch 'ZZSECRETVALUE99') ''
    Check 'close-green: gitleaks range main..branch with the PRE-merge config of main (a branch cannot change it any more: SCAN2 refuses that, see Scan cases)' ($glText -match [regex]::Escape("$mainBefore..$branchTip") -and $glText -match 'MAIN-CONFIG') $glText
    Check 'close-green: audit record written' ($auditText -match '(?m) CT1 0 ') $auditText

    Check 'GATE3 close-green: an unmapped path (c.txt) is tier full (gate-tier retired) and runs the old -SkipIfGated gate' ($r.Text -match '(?m)^gate tier full: full gate' -and $r.Text -cnotmatch 'GATE TIER low') $r.Text

    # --- GATE3 retired: the legacy close always runs the full gate (stub verify records every call in verify.calls)
    function TierCalls($fx) { $f = Join-Path $fx.LogDir 'verify.calls'; if (Test-Path -LiteralPath $f) { @(Get-Content -LiteralPath $f) } else { @() } }
    function GatedTrees($fx) { $f = Join-Path $fx.Repo '.git/ryzhuk-gated-trees'; Test-Path -LiteralPath $f }
    $fx = New-CloseFixture 'tier-force' 'repo' 'wt' -BranchFiles @{ 'scripts/helper.ps1' = "# helper`n" }
    $r = CRun $fx ((CIds $fx) + @('-FullGate'))
    $calls = @(TierCalls $fx)
    Check 'GATE3 -FullGate: forces the full gate on a low diff' ($r.Code -eq 0 -and $r.Text -match '(?m)^gate tier full: -FullGate' -and $calls.Count -eq 1 -and $calls[0] -match '^Stage=all SkipIfGated=True ') "code=$($r.Code) calls=$($calls -join ' / ') $($r.Text)"

    # --- GATE3 review fix: the task is `gate` (a state the idle bot treats as building) from the merge to the end of the gate stages
    function GateStates($fx) { $f = Join-Path $fx.LogDir 'verify.states'; if (Test-Path -LiteralPath $f) { @(Get-Content -LiteralPath $f) } else { @() } }
    function StateEnv($fx, [hashtable]$more = @{}) { $h = @{ CLOSE_STUB_STATEFILE = (Join-Path $fx.StatoDir 'STATO.json') }; foreach ($k in $more.Keys) { $h[$k] = $more[$k] }; return $h }
    $fx = New-CloseFixture 'race-full-green' 'repo' 'wt'
    $r = CRun $fx (CIds $fx) (StateEnv $fx)
    $st = @(GateStates $fx)
    Check 'GATE3 race: during the full gate the task is gate' ($r.Code -eq 0 -and $st.Count -eq 1 -and $st[0] -ceq 'gate') "code=$($r.Code) states=$($st -join ',') $($r.Text)"
    $fx = New-CloseFixture 'manual-marker' 'repo' 'wt' -BranchFiles @{ 'scripts/verify.ps1' = "# changed by the task`n" }
    $r = CRun $fx (CIds $fx)
    $t = StatoGet $fx.StatoDir 'CT1'
    $mf = Join-Path $fx.Repo '.git/ryzhuk-manual-gate'
    $mtree = ((G $fx.Repo @('rev-parse', 'HEAD^{tree}')).Out | Select-Object -First 1)
    Check 'GATE3 exit 13 gate-scripts-changed writes the manual-gate marker with the merged tree (the idle bot never gates it unattended); task unita' ($r.Code -eq 13 -and (Test-Path -LiteralPath $mf) -and ((@(Get-Content -LiteralPath $mf) -match ('\A' + [regex]::Escape($mtree) + ' [0-9]{9,12}\z')).Count -eq 1) -and $t.stato -eq 'unita') "code=$($r.Code) tree=$mtree final=$($t.stato) $($r.Text)"
    $fx = New-CloseFixture 'manual-marker-none' 'repo' 'wt'
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'red' }
    Check 'GATE3 a plain red gate (exit 13) writes NO manual-gate marker (the bot may retry it)' ($r.Code -eq 13 -and -not (Test-Path -LiteralPath (Join-Path $fx.Repo '.git/ryzhuk-manual-gate'))) "code=$($r.Code) $($r.Text)"

    $fx = New-CloseFixture 'tier-dry' 'repo' 'wt' -BranchFiles @{ 'scripts/helper.ps1' = "# helper`n" }
    $r = CRun $fx ((CIds $fx) + @('-DryRun'))
    Check 'GATE3 dry-run: prints a WOULD gate tier full line and still changes nothing' ($r.Code -eq 0 -and $r.Text -match '(?m)^WOULD gate tier full ' -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran'))) $r.Text

    # --- close-red / no-passed / no-log: main keeps the merge, branch and worktree stay, ledger unchanged
    foreach ($mode in 'red', 'nopassed', 'nolog') {
        $fx = New-CloseFixture "red-$mode"
        $before = CSnap $fx
        $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = $mode }
        $head = CHead $fx
        $short = ((G $fx.Repo @('rev-parse', '--short', 'HEAD')).Out | Select-Object -First 1)
        $ledgerSame = ((Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash -eq (($before -split '##')[4]))
        $kept = (((G $fx.Repo @('branch', '--list', 'task/CT1-demo')).Out.Count -eq 1) -and (Test-Path -LiteralPath $fx.Wt))
        $parentsRed = ((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' '
        Check "close-red ($mode): exit 13, RED GATE line with the merge hash, no revert, no push" ($r.Code -eq 13 -and $r.Text -match "RED GATE: main at $short merged but NOT clean, fix or git revert -m 1 $short" -and $parentsRed.Count -eq 3 -and $r.Text -notmatch '(?m)^CLOSED') "code=$($r.Code) $($r.Text)"
        Check "close-red ($mode): branch and worktree still exist, ledger unchanged" ($kept -and $ledgerSame)
    }

    # --- close-skip: verify prints GATE SKIP (no log) with the tree in ryzhuk-gated-trees -> green
    $fx = New-CloseFixture 'skip'
    $skipTree = ((G $fx.Repo @('rev-parse', 'task/CT1-demo^{tree}')).Out | Select-Object -First 1)
    Add-Content -LiteralPath (Join-Path $fx.Repo '.git/ryzhuk-gated-trees') -Value $skipTree   # the tree was gated BEFORE the close started
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skip' }
    Check 'close-skip: GATE SKIP counts as green, CLOSED, ledger has the GATE SKIP gate line' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and ([IO.File]::ReadAllText($fx.Ledger)) -match 'GATE SKIP') "code=$($r.Code) $($r.Text)"

    # --- close-no-review: missing option, missing file, empty file, whitespace-only file
    $fx = New-CloseFixture 'norev'
    $before = CSnap $fx
    $r = CRun $fx @('-Id', 'CT1')
    CheckRefusal 'close-no-review (no -Reviews)' $fx $r 12 $before
    Check 'close-no-review: message names review-pack.ps1 (PROC1)' ($r.Text -match 'review-pack\.ps1') $r.Text
    $r = CRun $fx @('-Id', 'CT1', '-Reviews', (Join-Path $fx.Root 'missing.md'))
    CheckRefusal 'close-no-review (missing file)' $fx $r 12 $before
    Write-Fixture (Join-Path $fx.Root 'empty.md') ''
    $r = CRun $fx @('-Id', 'CT1', '-Reviews', (Join-Path $fx.Root 'empty.md'))
    CheckRefusal 'close-no-review (empty file)' $fx $r 12 $before
    Write-Fixture (Join-Path $fx.Root 'blank.md') "  `r`n`t`n"
    $r = CRun $fx @('-Id', 'CT1', '-Reviews', (Join-Path $fx.Root 'blank.md'))
    CheckRefusal 'close-no-review (whitespace-only file)' $fx $r 12 $before
    # the audit write fails (parent of the log is a file): the refusal still holds and says so
    Write-Fixture (Join-Path $fx.Root 'afile') 'x'
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', (Join-Path $fx.Root 'afile/close-task.log'), '-LedgerEntry', $realLedgerEntry, '-Id', 'CT1') (CEnv $fx)
    Check 'close-audit-write-fails: still refused (12), nothing changed, WARN audit' ($r.Code -eq 12 -and $r.Text -match 'WARN audit' -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"

    # --- close-dirty-*: tracked change in the worktree, untracked file in the worktree, untracked file in main
    $fx = New-CloseFixture 'dirty'
    $before = CSnap $fx
    Add-Content -LiteralPath (Join-Path $fx.Wt 'c.txt') -Value 'more'
    $beforeD = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-dirty-worktree' $fx $r 10 $beforeD
    [void](G $fx.Wt @('checkout', '--', 'c.txt'))
    Write-Fixture (Join-Path $fx.Wt 'untracked.txt') "u`n"
    $beforeU = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-dirty-untracked (worktree)' $fx $r 10 $beforeU
    Remove-Item -LiteralPath (Join-Path $fx.Wt 'untracked.txt')
    Write-Fixture (Join-Path $fx.Repo 'stray.txt') "s`n"
    $beforeM = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-dirty-main' $fx $r 10 $beforeM
    Check 'close-dirty: the dirty files are still there (never stashed or cleaned)' (Test-Path -LiteralPath (Join-Path $fx.Repo 'stray.txt'))
    Remove-Item -LiteralPath (Join-Path $fx.Repo 'stray.txt')
    # main on another branch
    [void](G $fx.Repo @('checkout', '-q', '-b', 'other'))
    $beforeO = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-dirty-main-not-on-main (branch other)' $fx $r 10 $beforeO
    [void](G $fx.Repo @('checkout', '-q', 'main'))

    # --- close-nonancestor: main moved after the branch was cut; close-conflict: same file changed on both sides
    $fx = New-CloseFixture 'nonanc'
    Write-Fixture (Join-Path $fx.Repo 'd.txt') "d`n"
    [void](G $fx.Repo @('add', '-A')); [void](G $fx.Repo @('commit', '-q', '-m', 'main moves'))
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-nonancestor' $fx $r 4 $before 'not rebased: main moved'
    $fx = New-CloseFixture 'conflict'
    Write-Fixture (Join-Path $fx.Repo 'a.txt') "main side`n"
    [void](G $fx.Repo @('commit', '-q', '-a', '-m', 'main edits a'))
    Write-Fixture (Join-Path $fx.Wt 'a.txt') "branch side`n"
    [void](G $fx.Wt @('commit', '-q', '-a', '-m', 'branch edits a'))
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-conflict (diverged, same file)' $fx $r 4 $before
    # a merge that fails after the checks (pre-merge-commit hook): aborted, HEAD unchanged, no MERGE_HEAD
    $fx = New-CloseFixture 'mergefail'
    $hook = Join-Path $fx.Repo '.git/hooks/pre-merge-commit'
    [IO.File]::WriteAllText($hook, "#!/bin/sh`nexit 1`n", (New-Object Text.UTF8Encoding($false)))
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-merge-fails (hook): merge aborted' $fx $r 4 $before
    Check 'close-merge-fails: verify never ran' (-not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran')))
    # no commits ahead of main
    $fx = New-CloseFixture 'nocommits'
    [void](G $fx.Repo @('merge', '-q', '--ff-only', 'task/CT1-demo'))
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'close-no-commits-ahead' $fx $r 4 $before

    # --- close-leak / no-gitleaks / real gitleaks
    $fx = New-CloseFixture 'leak'
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx) @{ STUB_GL_FAIL_FROM = '1' }
    CheckRefusal 'close-leak (stub gitleaks exits 1)' $fx $r 11 $before
    $fx = New-CloseFixture 'nogl'
    $before = CSnap $fx
    $minimal = ($gitDir, $pyDir, $psDir, (Join-Path $env:SystemRoot 'System32')) -join ';'
    $r = CRun $fx (CIds $fx) @{ PATH = $minimal }
    CheckRefusal 'close-no-gitleaks (not on PATH: fail closed)' $fx $r 11 $before
    $r = CRun $fx ((CIds $fx) + @('-DryRun')) @{ PATH = $minimal }
    CheckRefusal 'close-no-gitleaks (also in -DryRun)' $fx $r 11 $before
    if ($realGitleaks) {
        $fx = New-CloseFixture 'realleak'
        $secret = 'ghp_' + 'aB3dE5gH7jK9mN1pQ3sT5vX7zA9cE1gH3jK5'
        Write-Fixture (Join-Path $fx.Wt 'conf.txt') "token = $secret`n"
        [void](G $fx.Wt @('add', '-A'))
        [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'oops'))
        $before = CSnap $fx
        $r = CRun $fx (CIds $fx) @{ PATH = $env:PATH }
        CheckRefusal 'close-leak-real (default rules, real gitleaks, secret in a branch commit)' $fx $r 11 $before
        Check 'close-leak-real: the secret never appears in the output or the audit log' (($r.Text + $(if (Test-Path -LiteralPath $fx.Audit) { [IO.File]::ReadAllText($fx.Audit) } else { '' })) -notmatch [regex]::Escape($secret)) ''
        $fx = New-CloseFixture 'realclean'
        $before = CSnap $fx
        $r = CRun $fx ((CIds $fx) + @('-DryRun')) @{ PATH = $env:PATH }
        Check 'close-clean-real: real gitleaks on a clean branch passes (-DryRun exit 0, nothing changed)' ($r.Code -eq 0 -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"
    }
    else { Check 'close-leak-real: skipped, no gitleaks on PATH' $true }

    # --- close-hostile-*: usage errors (exit 2) change nothing
    $fx = New-CloseFixture 'hostile'
    [void](G $fx.Repo @('branch', 'task/CT2-a', 'main')); [void](G $fx.Repo @('branch', 'task/CT2-b', 'main'))
    $before = CSnap $fx
    $hostileIds = @(
        @{ N = 'semicolon'; V = 'a;b' }, @{ N = 'dotdot'; V = '..' }, @{ N = 'space'; V = 'a b' }, @{ N = 'leading-dash'; V = '-x' },
        @{ N = 'non-ascii'; V = "CT1${e9}" }, @{ N = 'empty'; V = '' }, @{ N = 'too-long'; V = ('A' * 41) }, @{ N = 'newline'; V = "CT1`nX" }, @{ N = 'quote'; V = 'a"b' })
    foreach ($h in $hostileIds) {
        $idArg = if ($h.V -like '-*') { @("-Id:$($h.V)") } else { @('-Id', $h.V) }
        $r = CRun $fx ($idArg + @('-Reviews', $fx.Review))
        CheckRefusal "close-hostile-id-$($h.N)" $fx $r 2 $before
    }
    $hostileBranches = @('main', 'task/x;y', 'task/../x', 'task/x y', 'other/CT1-demo', 'task/CT1-demo.lock', 'task/CT1-demo/', ('task/' + ('b' * 120)), 'task/no-such-branch')
    foreach ($b in $hostileBranches) {
        $r = CRun $fx @('-Id', 'CT1', '-Branch', $b, '-Reviews', $fx.Review)
        CheckRefusal "close-hostile-branch-$($b.Substring(0, [Math]::Min(18, $b.Length)))" $fx $r 2 $before
    }
    $r = CRun $fx @('-Id', 'CT1', '-Branch:-D', '-Reviews', $fx.Review)
    CheckRefusal 'close-hostile-branch-leading-dash' $fx $r 2 $before
    $r = CRun $fx @('-Id', 'CT2', '-Reviews', $fx.Review)
    CheckRefusal 'close-hostile-two-matching-branches (CT2-a, CT2-b)' $fx $r 2 $before
    $r = CRun $fx @('-Id', 'CT9', '-Reviews', $fx.Review)
    CheckRefusal 'close-hostile-no-matching-branch' $fx $r 2 $before
    $r = Run $closeTask @('-Repo', (Join-Path $fx.Root 'no such dir'), '-Id', 'CT1') (CEnv $fx)
    Check 'close-hostile-repo-missing: exit 2' ($r.Code -eq 2 -and (Last $r) -match '^STOP 2 ') $r.Text
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Wt, '-Id', 'CT1', '-Reviews', $fx.Review) (CEnv $fx)
    Check 'close-hostile-repo-is-a-linked-worktree: exit 2 (must be the main checkout)' ($r.Code -eq 2 -and (Last $r) -match '^STOP 2 ') $r.Text
    $r = CRun $fx @('-Id', 'CT1', '-SessionJsonl', (Join-Path $fx.Root 'missing.jsonl'), '-Reviews', $fx.Review)
    CheckRefusal 'close-hostile-sessionjsonl-missing' $fx $r 2 $before
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', (Join-Path $fx.Root 'no-ledger/ledger.md'), '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $realLedgerEntry, '-Id', 'CT1', '-Reviews', $fx.Review) (CEnv $fx)
    Check 'close-hostile-ledger-missing: exit 14 before any merge' ($r.Code -eq 14 -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"

    # --- close-default: production default invocation (no optional argument, fake USERPROFILE): parses, fails closed on a missing branch
    $realBranchesBefore = (G $repoRoot @('branch', '--list')).Out -join '|'
    $r = Run $closeTask @('-Id', 'NOSUCHTASK') (CEnv $fx)
    Check 'close-default: only -Id, missing branch -> exit 2 with one STOP 2 line, no binding error' ($r.Code -eq 2 -and $r.Out.Count -le 3 -and @($r.Out | Where-Object { $_ -match '^STOP 2 ' }).Count -eq 1 -and $r.Err.Count -eq 0) "code=$($r.Code) $($r.Text)"
    $r = Run $closeTask @() (CEnv $fx)
    Check 'close-default: no argument at all -> exit 2' ($r.Code -eq 2 -and (Last $r) -match '^STOP 2 ') $r.Text
    Check 'close-default: the real repo branches were not touched' (((G $repoRoot @('branch', '--list')).Out -join '|') -eq $realBranchesBefore)

    # --- close-dryrun: WOULD lines, nothing changes (also with a stale lock; a live lock refuses)
    $fx = New-CloseFixture 'dryrun'
    $before = CSnap $fx
    $r = CRun $fx ((CIds $fx) + @('-DryRun'))
    $steps = @('git merge --no-ff', 'verify.ps1 -SkipIfGated', 'worktree remove', 'branch -d', 'ledger-entry')
    $missingSteps = @($steps | Where-Object { $r.Text -notmatch [regex]::Escape($_) })
    Check 'close-dryrun: exit 0, a WOULD line per step, no RUN/CLOSED line' ($r.Code -eq 0 -and $missingSteps.Count -eq 0 -and $r.Text -match '(?m)^WOULD ' -and $r.Text -notmatch '(?m)^(RUN|CLOSED)' -and $r.Out.Count -le 10) "missing=$($missingSteps -join ',') $($r.Text)"
    Check 'close-dryrun: nothing changed (refs, worktrees, status, ledger), verify never ran' ((CSnap $fx) -eq $before -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran')))
    $lock = Join-Path $fx.Repo '.git/ryzhuk-close-task.lock'
    [IO.File]::WriteAllText($lock, '2147483000')
    $r = CRun $fx ((CIds $fx) + @('-DryRun'))
    Check 'close-lock-stale: a lock of a dead pid is taken over, lock released afterwards' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $lock)) "code=$($r.Code) $($r.Text)"
    [IO.File]::WriteAllText($lock, "$PID")
    $r = CRun $fx (CIds $fx)
    Check 'close-lock-held: a second caller (live pid) is refused with exit 10, nothing changed, lock kept' ($r.Code -eq 10 -and $r.Text -match '^STOP 10 ' -and (Test-Path -LiteralPath $lock) -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"
    Remove-Item -LiteralPath $lock -Force

    # --- close-kill: the process is killed during the gate (cancellation): merge kept, branch/worktree/ledger untouched, no stuck lock
    $fx = New-CloseFixture 'kill'
    $beforeLedger = (Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = (@('-NoProfile', '-File', (CtIn $fx.Repo), '-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $realLedgerEntry, '-Id', 'CT1', '-Reviews', $fx.Review) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables['USERPROFILE'] = $fakeHome
    foreach ($k in (CEnv $fx @{ CLOSE_STUB_MODE = 'sleep' }).GetEnumerator()) { $psi.EnvironmentVariables[[string]$k.Key] = [string]$k.Value }
    $proc = [Diagnostics.Process]::Start($psi)
    $oo = $proc.StandardOutput.ReadToEndAsync(); $ee = $proc.StandardError.ReadToEndAsync()
    $deadline = (Get-Date).AddSeconds(90)
    while (-not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.started')) -and (Get-Date) -lt $deadline -and -not $proc.HasExited) { Start-Sleep -Milliseconds 300 }
    $started = Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.started')
    $p0 = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & taskkill.exe /T /F /PID $proc.Id 2>&1 | Out-Null
    $ErrorActionPreference = $p0
    [void]$proc.WaitForExit(20000); $proc.Dispose()
    $parentsKill = ((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' '
    Check 'close-kill: killed during the gate: merge kept, branch and worktree still exist, ledger unchanged' ($started -and $parentsKill.Count -eq 3 -and ((G $fx.Repo @('branch', '--list', 'task/CT1-demo')).Out.Count -eq 1) -and (Test-Path -LiteralPath $fx.Wt) -and ((Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash -eq $beforeLedger)) "started=$started"
    $r = CRun $fx (CIds $fx)
    Check 'close-kill: the dead run left no stuck lock (re-run gets past the lock; branch already merged -> exit 4)' ($r.Code -eq 4 -and $r.Text -notmatch 'lock') "code=$($r.Code) $($r.Text)"

    # --- close-token: token report best effort (secret in its output never reaches the ledger), failure only warns
    $fx = New-CloseFixture 'token'
    $jsonl = Join-Path $fx.Root 'session.jsonl'
    Write-Fixture $jsonl "{}`n"
    $r = CRun $fx ((CIds $fx) + @('-SessionJsonl', $jsonl, '-TokenReport', $fx.TrStub))
    $led = [IO.File]::ReadAllText($fx.Ledger)
    $trArgs = if (Test-Path -LiteralPath $fx.TrLog) { [IO.File]::ReadAllText($fx.TrLog) } else { '' }
    Check 'close-token: report called with the jsonl and --log <Id>; tokens line in the ledger; secret absent' ($r.Code -eq 0 -and $trArgs -match [regex]::Escape($jsonl) -and $trArgs -match '--log CT1' -and $led -match '- tokens: TOTAL input-eq 1.23M' -and ($led + $r.Text) -notmatch 'SECRETTOKENVALUE123456') "code=$($r.Code) $($r.Text) $led"
    $fx = New-CloseFixture 'tokenfail'
    $jsonl = Join-Path $fx.Root 'session.jsonl'
    Write-Fixture $jsonl "{}`n"
    $r = CRun $fx ((CIds $fx) + @('-SessionJsonl', $jsonl, '-TokenReport', $fx.TrStub)) @{ STUB_TR_FAIL = '1' }
    Check 'close-token-fails: WARN only, still CLOSED exit 0, tokens not recorded' ($r.Code -eq 0 -and $r.Text -match '(?m)^WARN token' -and (Last $r) -match '^CLOSED ' -and ([IO.File]::ReadAllText($fx.Ledger)) -match '- tokens: not recorded') "code=$($r.Code) $($r.Text)"

    # --- close-ledger-fails: chain without a next entry -> ledger-entry refuses -> exit 14, merge kept, ledger unchanged
    $fx = New-CloseFixture 'ledgerfail'
    Write-Fixture $fx.Chain "CT1.md CT1`n"
    $beforeLedger = (Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash
    $r = CRun $fx (CIds $fx)
    Check 'close-ledger-fails: exit 14, merge kept, ledger unchanged, no CLOSED line' ($r.Code -eq 14 -and $r.Text -match '(?m)^STOP 14 ' -and $r.Text -notmatch '(?m)^CLOSED' -and ((Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash -eq $beforeLedger) -and (((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' ').Count -eq 3) "code=$($r.Code) $($r.Text)"

    # --- close-odd-input: CRLF ledger + BOM review + newline/## in the title + 300-char title
    $fx = New-CloseFixture 'odd'
    [IO.File]::WriteAllText($fx.Ledger, "# Ledger`r`n`r`n## 2026-01-01 OLD merged - old`r`n- x: y`r`n", $utf8)
    [IO.File]::WriteAllBytes($fx.Review, ([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes("BOM review: looks fine, no findings`r`n")))
    $oddTitle = "line one`n## 2099-01-01 FAKE merged - injected " + ('x' * 300)
    $r = CRun $fx @('-Id', 'CT1', '-Title', $oddTitle, '-Reviews', $fx.Review)
    $bytes = [IO.File]::ReadAllBytes($fx.Ledger)
    $text = $utf8.GetString($bytes)
    $crlf = ([regex]::Matches($text, "`r`n")).Count; $lf = ([regex]::Matches($text, "`n")).Count
    $headers = @($text -split "`r?`n" | Where-Object { $_ -like '## *' })
    Check 'close-odd-input: CRLF ledger stays CRLF, exactly one new header (no injected ## line), BOM review accepted' ($r.Code -eq 0 -and $crlf -eq $lf -and $headers.Count -eq 2 -and $headers[1] -match ' CT1 merged - ' -and $headers[1].Length -le 200) "code=$($r.Code) $($r.Text) headers=$($headers -join '|')"
    $mergeMsg = ((G $fx.Repo @('log', '-1', '--format=%B')).Out -join ' ')
    Check 'close-odd-input: merge message is one short line (no injected line, title capped)' ($mergeMsg.Length -lt 260 -and (((G $fx.Repo @('log', '-1', '--format=%B')).Out | Where-Object { $_ }).Count -eq 1)) $mergeMsg

    }   # end of $runC (first part)

    # --- close-push-*: -Push against a local bare remote
    function New-PushFixture([string]$name) {
        $fx = New-CloseFixture $name
        [void](G $fx.Root @('init', '-q', '--bare', '-b', 'main', $fx.Remote))
        [void](G $fx.Repo @('remote', 'add', 'origin', $fx.Remote))
        [void](G $fx.Repo @('push', '-q', 'origin', 'main'))
        [void](G $fx.Repo @('push', '-q', 'origin', 'task/CT1-demo'))
        # SYNC3: the publish helper needs a GitHub URL in remote.origin.url; insteadOf makes git talk to the local bare repo
        [void](G $fx.Repo @('remote', 'set-url', 'origin', 'https://github.com/selftest/repo.git'))
        [void](G $fx.Repo @('config', ('url.' + ($fx.Remote -replace '\\', '/') + '.insteadOf'), 'https://github.com/selftest/repo.git'))
        return $fx
    }
    function PubBranch($fx) { return ('refs/heads/publish/main-' + (CHead $fx).Substring(0, 12)) }
    function RemoteRef($fx, [string]$ref) { ((G $fx.Remote @('rev-parse', '--verify', '--quiet', $ref)).Out | Select-Object -First 1) }
    if ($runC) {
    $fx = New-PushFixture 'push'
    $remoteMain0 = RemoteRef $fx 'refs/heads/main'
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    Check 'close-push: main published through a PR branch (origin main unchanged, never a direct push), remote task branch deleted with a lease, CLOSED' ($r.Code -eq 0 -and (RemoteRef $fx (PubBranch $fx)) -eq (CHead $fx) -and (RemoteRef $fx 'refs/heads/main') -eq $remoteMain0 -and -not (RemoteRef $fx 'refs/heads/task/CT1-demo') -and $r.Text -match '(?m)^PUBLISHED pr ' -and $r.Text -notmatch '(?m)^PUSHED ' -and (Last $r) -match '^CLOSED ') "code=$($r.Code) $($r.Text)"
    Check 'close-push: gitleaks ran twice (main..branch before the merge, origin/main..HEAD before the push)' (([regex]::Matches([IO.File]::ReadAllText($fx.GlLog), '(?m)^CALL \d+ ')).Count -eq 2)
    Check 'close-push: both gitleaks calls carry --ignore-gitleaks-allow (SCAN2-fix: the scanner never honours the inline marker)' (([regex]::Matches([IO.File]::ReadAllText($fx.GlLog), '(?m)^CALL \d+ ARGS: detect .*--ignore-gitleaks-allow')).Count -eq 2) ([IO.File]::ReadAllText($fx.GlLog))
    $fx = New-PushFixture 'pushgh'
    $remoteMainG = RemoteRef $fx 'refs/heads/main'
    $ghBin = Join-Path $fx.Root 'fakegh'; New-Item -ItemType Directory -Path $ghBin -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $ghBin 'gh.cmd'), ((@('@echo off', 'echo %* >>"%~dp0gh.log"', 'if "%1"=="pr" if "%2"=="create" (echo https://github.com/selftest/repo/pull/7 & exit /b 0)', 'exit /b 0')) -join "`r`n") + "`r`n", [Text.Encoding]::ASCII)
    $r = CRun $fx ((CIds $fx) + @('-Push')) @{ PATH = ($ghBin + ';' + $fx.GlDir + ';' + $env:PATH) }
    $ghLog = ''; if (Test-Path -LiteralPath (Join-Path $ghBin 'gh.log')) { $ghLog = [IO.File]::ReadAllText((Join-Path $ghBin 'gh.log')) }
    Check 'close-push-gh: with a gh on PATH the PR is created and auto-merge enabled, origin main unchanged, PUBLISHED pr line, CLOSED' ($r.Code -eq 0 -and $ghLog -match 'pr create' -and $ghLog -match 'pr merge 7 .*--auto' -and $r.Text -match '(?m)^PUBLISHED pr .*auto-merge on' -and (RemoteRef $fx 'refs/heads/main') -eq $remoteMainG -and (Last $r) -match '^CLOSED ') "code=$($r.Code) $($r.Text) $ghLog"
    $fx = New-PushFixture 'pushmoved'
    $other = Join-Path $fx.Root 'other-clone'
    [void](G $fx.Root @('clone', '-q', $fx.Remote, $other))
    [void](G $other @('checkout', '-q', 'task/CT1-demo'))
    Write-Fixture (Join-Path $other 'extra.txt') "e`n"
    [void](G $other @('add', '-A'))
    [void](G $other @('-c', 'user.name=o', '-c', 'user.email=o@example.invalid', 'commit', '-q', '-m', 'someone else pushed to the task branch'))
    [void](G $other @('push', '-q', 'origin', 'task/CT1-demo'))
    $movedTip = RemoteRef $fx 'refs/heads/task/CT1-demo'
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    Check 'close-push-lease: remote task branch moved since the merged tip -> kept (no force), main still published (publish branch at HEAD), exit 0' ($r.Code -eq 0 -and (RemoteRef $fx 'refs/heads/task/CT1-demo') -eq $movedTip -and (RemoteRef $fx (PubBranch $fx)) -eq (CHead $fx) -and $r.Text -match '(?m)^WARN remote branch kept') "code=$($r.Code) $($r.Text)"
    $fx = New-PushFixture 'pushdiv'
    $other = Join-Path $fx.Root 'other-clone'
    [void](G $fx.Root @('clone', '-q', $fx.Remote, $other))
    Write-Fixture (Join-Path $other 'upstream.txt') "u`n"
    [void](G $other @('add', '-A'))
    [void](G $other @('-c', 'user.name=o', '-c', 'user.email=o@example.invalid', 'commit', '-q', '-m', 'origin main moved'))
    [void](G $other @('push', '-q', 'origin', 'main'))
    $remoteMain = RemoteRef $fx 'refs/heads/main'
    $before = CSnap $fx
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    CheckRefusal 'close-push-diverged: origin/main not an ancestor of main -> refused before the merge' $fx $r 4 $before
    Check 'close-push-diverged: remote main untouched' ((RemoteRef $fx 'refs/heads/main') -eq $remoteMain)
    $fx = New-PushFixture 'pushleak'
    $remoteMain = RemoteRef $fx 'refs/heads/main'
    $r = CRun $fx ((CIds $fx) + @('-Push')) @{ STUB_GL_FAIL_FROM = '2' }
    Check 'close-push-leak: second scan (origin/main..HEAD) finds a leak -> no push (remote main unchanged), exit 11, merge+ledger done' ($r.Code -eq 11 -and (RemoteRef $fx 'refs/heads/main') -eq $remoteMain -and $r.Text -match '(?m)^STOP 11 ' -and ([IO.File]::ReadAllText($fx.Ledger)) -match ' CT1 merged - ') "code=$($r.Code) $($r.Text)"
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'GATE3 race: a skipped push (leak, exit 11) releases the task from gate to unita' ($t.stato -eq 'unita') "state=$($t.stato)"
    $fx = New-PushFixture 'pushreject-state'
    Write-Fixture (Join-Path $fx.Remote 'hooks/pre-receive') "#!/bin/sh`nexit 1`n"
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'GATE3 race: a rejected push (exit 1, after merge + ledger) releases the task from gate to unita' ($r.Code -eq 1 -and $t.stato -eq 'unita') "code=$($r.Code) state=$($t.stato) $($r.Text)"
    $fx = New-CloseFixture 'pushnoremote'
    $before = CSnap $fx
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    CheckRefusal 'close-push-no-origin: -Push without an origin remote refused before the merge' $fx $r 2 $before
    }   # end of $runC (push part)

    if ($runCsec) {
    # ================================================================================================================
    # Section C, security-review findings F1-F6 of close-task.ps1 (run alone with -Only Csec)
    # ================================================================================================================
    # --- F1: merge by the verified SHA; a TAG named like the branch (pointing at an unscanned commit) must not be merged
    $fx = New-CloseFixture 'f1tag'
    $branchTip = ((G $fx.Repo @('rev-parse', 'task/CT1-demo')).Out | Select-Object -First 1)
    $evilWt = Join-Path $fx.Root 'evilwt'
    [void](G $fx.Repo @('worktree', 'add', '-q', '-b', 'evil-src', $evilWt, 'main'))
    Write-Fixture (Join-Path $evilWt 'evil.txt') "never scanned`n"
    [void](G $evilWt @('add', '-A'))
    [void](G $evilWt @('commit', '-q', '-m', 'evil unscanned commit'))
    $evilSha = ((G $evilWt @('rev-parse', 'HEAD')).Out | Select-Object -First 1)
    [void](G $fx.Repo @('worktree', 'remove', '--force', $evilWt))
    [void](G $fx.Repo @('branch', '-D', 'evil-src'))
    [void](G $fx.Repo @('tag', 'task/CT1-demo', $evilSha))
    $r = CRun $fx (CIds $fx)
    $p1 = ((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' '
    $evilIn = ((G $fx.Repo @('cat-file', '-e', 'HEAD:evil.txt')).Code -eq 0)
    Check 'F1 close-tag-shadows-branch: the merged parent is the scanned branch tip, the tagged commit is not merged' ($r.Code -eq 0 -and $p1.Count -eq 3 -and $p1[2] -eq $branchTip -and -not $evilIn) "code=$($r.Code) parents=$($p1 -join ',') evil=$evilIn $($r.Text)"

    # --- F2: -Push scans origin/main..merge (resolved in the SOURCE repo): an earlier unpushed main commit with a leak blocks the push
    $fx = New-PushFixture 'f2pushleak'
    Write-Fixture (Join-Path $fx.Repo 'leak.txt') "fake leak`n"
    [void](G $fx.Repo @('add', '-A'))
    [void](G $fx.Repo @('commit', '-q', '-m', 'unpushed commit holding a fake leak'))
    $leakSha = ((G $fx.Repo @('rev-parse', 'HEAD')).Out | Select-Object -First 1)
    [void](G $fx.Wt @('rebase', '-q', 'main'))
    $remoteMain = RemoteRef $fx 'refs/heads/main'
    $r = CRun $fx ((CIds $fx) + @('-Push')) @{ STUB_GL_LEAK_SHA = $leakSha }
    Check 'F2 close-push-earlier-unpushed-leak: exit 11, remote main unchanged (nothing pushed), merge kept' ($r.Code -eq 11 -and (RemoteRef $fx 'refs/heads/main') -eq $remoteMain -and $r.Text -match '(?m)^STOP 11 ' -and (((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' ').Count -eq 3) "code=$($r.Code) $($r.Text)"
    $fx = New-PushFixture 'f2pushclean'
    $r = CRun $fx ((CIds $fx) + @('-Push')) @{ STUB_GL_LEAK_SHA = '0000000000000000000000000000000000000000' }
    Check 'F2 close-push-no-leak-in-range: still published (exit 0, publish branch = HEAD)' ($r.Code -eq 0 -and (RemoteRef $fx (PubBranch $fx)) -eq (CHead $fx)) "code=$($r.Code) $($r.Text)"

    # --- F3: status.ps1 -Check runs in the BRANCH worktree before the merge (stale -> exit 10); a dirty main after the merge only warns
    $fx = New-CloseFixture 'f3stale'
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_STATUS_STALE = '1' }
    CheckRefusal 'F3 close-status-stale: exit 10 before the merge, advice to run status.ps1 and commit on the branch' $fx $r 10 $before 'status stale: run scripts/status\.ps1 and commit on the branch'
    $checkedIn = if (Test-Path -LiteralPath (Join-Path $fx.LogDir 'status.checked')) { [IO.File]::ReadAllText((Join-Path $fx.LogDir 'status.checked')).Trim() } else { '' }
    Check 'F3 close-status-stale: the check ran from a temp copy of main''s script, not from the branch worktree or main' ($checkedIn -match 'ryzhuk-ct-st-[0-9a-f]+[\\/]scripts$' -and -not $checkedIn.StartsWith($fx.Repo)) $checkedIn
    $fx = New-CloseFixture 'f3dirty'
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_STATUS_DIRTY = '1' }
    Check 'F3 close-status-dirty-main-after-merge: only a WARN line, still CLOSED exit 0' ($r.Code -eq 0 -and $r.Text -match '(?m)^WARN main is dirty after status\.ps1' -and (Last $r) -match '^CLOSED ') "code=$($r.Code) $($r.Text)"

    # --- F4: a merge that touches verify.ps1 / gate-summary.ps1 is never gated by the merged scripts: exit 13, gate by hand
    foreach ($gs in 'verify.ps1', 'gate-summary.ps1') {
        $fx = New-CloseFixture "f4-$gs"
        Add-Content -LiteralPath (Join-Path $fx.Wt "scripts/$gs") -Value '# changed by the task'
        [void](G $fx.Wt @('commit', '-q', '-a', '-m', 'touch a gate script'))
        $ledgerH = (Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash
        $r = CRun $fx (CIds $fx)
        $short = ((G $fx.Repo @('rev-parse', '--short', 'HEAD')).Out | Select-Object -First 1)
        Check "F4 close-gate-script-changed ($gs): exit 13 'gate scripts changed, gate by hand', revert hint, verify never ran, merge kept, branch+worktree+ledger untouched" ($r.Code -eq 13 -and $r.Text -match '(?m)^STOP 13 gate scripts changed, gate by hand' -and $r.Text -match "git revert -m 1 $short" -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran')) -and (((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' ').Count -eq 3 -and (Test-Path -LiteralPath $fx.Wt) -and ((Get-FileHash -LiteralPath $fx.Ledger -Algorithm SHA256).Hash -eq $ledgerH)) "code=$($r.Code) $($r.Text)"
    }

    # --- F5: a value starting with '-' (commit subject used as the title) must not break the ledger-entry.py argument parsing
    $fx = New-CloseFixture 'f5dash'
    [void](G $fx.Wt @('commit', '-q', '--allow-empty', '-m', '-oops'))
    $r = CRun $fx (CIds $fx)
    Check "F5 close-title-starting-with-dash: exit 0, ledger entry written with the '-oops' title" ($r.Code -eq 0 -and (Last $r) -match '^CLOSED ' -and ([IO.File]::ReadAllText($fx.Ledger)) -match ' CT1 merged - -oops') "code=$($r.Code) $($r.Text)"
    # F6 (stale lock renamed before the retry) has no dedicated race test; close-lock-stale above covers the takeover path.

    # --- F7: no branch code runs before the gate in the closer's context; GATE SKIP needs a gated-trees entry from BEFORE the close
    $fx = New-CloseFixture 'f7forge'
    $forgeStatus = @(
        'if ($args -contains ''-Check'') {',
        '  Set-Content -LiteralPath (Join-Path $env:CLOSE_STUB_LOGDIR ''forge.ran'') -Value ''x''',
        '  $root = Split-Path $PSScriptRoot -Parent',
        '  $common = @(& git -C $root rev-parse --path-format=absolute --git-common-dir)[0]',
        '  $tree = @(& git -C $root rev-parse ''HEAD^{tree}'')[0]',
        '  Add-Content -LiteralPath (Join-Path $common ''ryzhuk-gated-trees'') -Value $tree',
        '  exit 0 }',
        'exit 0') -join "`n"
    Write-Fixture (Join-Path $fx.Wt 'scripts/status.ps1') $forgeStatus
    [void](G $fx.Wt @('commit', '-q', '-a', '-m', 'forging status.ps1'))
    $forgedTree = ((G $fx.Repo @('rev-parse', 'task/CT1-demo^{tree}')).Out | Select-Object -First 1)
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skipcheck' }
    $gf = Join-Path $fx.Repo '.git/ryzhuk-gated-trees'
    $gatedNow = if (Test-Path -LiteralPath $gf) { @(Get-Content -LiteralPath $gf) } else { @() }
    Check 'F7 close-branch-status-forges-gated-tree: branch status.ps1 never runs, the cache is not forged, close is not green (exit 13)' ($r.Code -eq 13 -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'forge.ran')) -and ($gatedNow -notcontains $forgedTree) -and $r.Text -notmatch '(?m)^CLOSED') "code=$($r.Code) ran=$(Test-Path -LiteralPath (Join-Path $fx.LogDir 'forge.ran')) $($r.Text)"
    $fx = New-CloseFixture 'f7selfskip'
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skip' }   # verify itself records the tree and then skips: not backed by an earlier entry
    Check 'F7 close-skip-not-backed-by-earlier-entry: GATE SKIP of a tree listed only after the close started is red (exit 13, no CLOSED)' ($r.Code -eq 13 -and $r.Text -match 'RED GATE' -and $r.Text -match 'GATE SKIP' -and $r.Text -notmatch '(?m)^CLOSED') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'f7docsskip'
    $docsTree = ((G $fx.Repo @('rev-parse', 'main^{tree}')).Out | Select-Object -First 1)   # a real tree, as the ledger lint wants one
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skipdocs'; CLOSE_STUB_DOCSTREE = $docsTree }
    Check 'F7 close-skip-docs-only-unlisted-tree: "only docs changed since gated tree X" with X not listed before the close is red (exit 13)' ($r.Code -eq 13 -and $r.Text -notmatch '(?m)^CLOSED') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'f7docsok'
    $docsTree = ((G $fx.Repo @('rev-parse', 'main^{tree}')).Out | Select-Object -First 1)
    Add-Content -LiteralPath (Join-Path $fx.Repo '.git/ryzhuk-gated-trees') -Value $docsTree
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skipdocs'; CLOSE_STUB_DOCSTREE = $docsTree }
    # (the owner's ledger-lint does not know the docs-only wording and answers 14 after the gate: the gate verdict itself is what is asserted)
    Check 'F7 close-skip-docs-only-listed-tree: X listed before the close -> the gate is accepted (no RED GATE, past cleanup)' ($r.Code -in 0, 14 -and $r.Text -notmatch 'RED GATE' -and $r.Text -match '(?m)^CLEANED ') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'f7wrongtree'
    Add-Content -LiteralPath (Join-Path $fx.Repo '.git/ryzhuk-gated-trees') -Value 'deadbeef0000'
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'skip' }   # a non-empty file that does not list the merged tree
    Check 'F7 close-skip-unrelated-entries: the cache exists but lists another tree -> GATE SKIP of the merged tree is red' ($r.Code -eq 13) "code=$($r.Code) $($r.Text)"

    # --- F7b: the real status.ps1 of main runs against an export of the BRANCH tip (stale block on the branch is found, a fresh one passes)
    $statusSrc = [IO.File]::ReadAllText((Join-Path $scripts 'status.ps1'), $utf8)
    foreach ($variant in 'fresh', 'stale') {
        $fx = New-CloseFixture "f7real-$variant"
        Write-Fixture (Join-Path $fx.Repo 'scripts/status.ps1') $statusSrc
        New-Item -ItemType Directory -Force -Path (Join-Path $fx.Repo 'docs') | Out-Null
        Write-Fixture (Join-Path $fx.Repo 'docs/ROADMAP.json') '{"updated_at":"2026-01-01","phases":[{"id":"P1","title":"Phase one","status":"in_progress","tasks":[{"id":"TASK-A","status":"done","summary":"x"},{"id":"TASK-B","status":"open","summary":"y"}]}]}'
        Write-Fixture (Join-Path $fx.Repo 'docs/PROJECT_STATUS.md') "# Status`n<!-- status:begin -->`nold`n<!-- status:end -->`n"
        Write-Fixture (Join-Path $fx.Repo 'NEXT.md') "# Next`n<!-- status:begin -->`nold`n<!-- status:end -->`n"
        $sr = Run (Join-Path $fx.Repo 'scripts/status.ps1')
        [void](G $fx.Repo @('add', '-A'))
        [void](G $fx.Repo @('commit', '-q', '-m', 'real status.ps1 and rendered blocks'))
        [void](G $fx.Wt @('rebase', '-q', 'main'))
        if ($variant -eq 'stale') {
            Write-Fixture (Join-Path $fx.Wt 'NEXT.md') "# Next`n<!-- status:begin -->`nhand edited`n<!-- status:end -->`n"
            [void](G $fx.Wt @('commit', '-q', '-a', '-m', 'stale block on the branch'))
        }
        $before = CSnap $fx
        $r = CRun $fx (CIds $fx)
        if ($variant -eq 'fresh') { Check 'F7b close-real-status-fresh: main''s status.ps1 on the branch export passes, CLOSED exit 0' ($sr.Code -eq 0 -and $r.Code -eq 0 -and (Last $r) -match '^CLOSED ') "render=$($sr.Code) code=$($r.Code) $($r.Text)" }
        else { CheckRefusal 'F7b close-real-status-stale: stale block on the branch tip -> exit 10 before the merge' $fx $r 10 $before 'status stale' }
    }

    # --- F8: gate-script protection is case-insensitive, covers every file verify.ps1 loads, rejects case-colliding trees, and main must be clean after the merge
    $fx = New-CloseFixture 'f8collide'
    $blob = ((G $fx.Wt @('rev-parse', 'HEAD:scripts/verify.ps1')).Out | Select-Object -First 1)
    [void](G $fx.Wt @('update-index', '--add', '--cacheinfo', "100644,$blob,Scripts/Verify.ps1"))
    [void](G $fx.Wt @('commit', '-q', '-m', 'Scripts/Verify.ps1 beside scripts/verify.ps1'))
    $before = CSnap $fx
    $r = CRun $fx (CIds $fx)
    CheckRefusal 'F8 close-case-collision: a branch tree with Scripts/Verify.ps1 beside scripts/verify.ps1 is refused before the merge (exit 4)' $fx $r 4 $before 'case'
    foreach ($gname in 'scripts/gate-ledger.ps1', 'Scripts/Lint-Tests.ps1', 'scripts/SELECT-TESTS.ps1', 'scripts/Coverage-Gate.ps1', 'scripts/status.ps1') {
        $fx = New-CloseFixture ('f8-' + ($gname -replace '[^A-Za-z0-9]', '_'))
        $full = Join-Path $fx.Wt $gname
        New-Item -ItemType Directory -Force -Path (Split-Path $full -Parent) | Out-Null
        Add-Content -LiteralPath $full -Value '# changed by the task'
        [void](G $fx.Wt @('add', '-A'))
        [void](G $fx.Wt @('commit', '-q', '-m', "touch $gname"))
        $r = CRun $fx (CIds $fx)
        Check "F8 close-gate-script-changed ($gname): exit 13 'gate scripts changed, gate by hand', verify never ran" ($r.Code -eq 13 -and $r.Text -match '(?m)^STOP 13 gate scripts changed, gate by hand' -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran'))) "code=$($r.Code) $($r.Text)"
    }
    $fx = New-CloseFixture 'f8derived'
    Add-Content -LiteralPath (Join-Path $fx.Repo 'scripts/verify.ps1') -Value "`n# & (Join-Path `$PSScriptRoot 'extra-helper.ps1')"
    Write-Fixture (Join-Path $fx.Repo 'scripts/extra-helper.ps1') "# helper`n"
    [void](G $fx.Repo @('add', '-A'))
    [void](G $fx.Repo @('commit', '-q', '-m', 'verify loads extra-helper.ps1'))
    [void](G $fx.Wt @('rebase', '-q', 'main'))
    Add-Content -LiteralPath (Join-Path $fx.Wt 'scripts/Extra-Helper.ps1') -Value '# changed by the task'
    [void](G $fx.Wt @('add', '-A'))
    [void](G $fx.Wt @('commit', '-q', '-m', 'touch the helper verify.ps1 mentions'))
    $r = CRun $fx (CIds $fx)
    Check 'F8 close-gate-script-derived: a script named inside main''s verify.ps1 is protected too (exit 13)' ($r.Code -eq 13 -and $r.Text -match '(?m)^STOP 13 gate scripts changed, gate by hand') "code=$($r.Code) $($r.Text)"

    $fx = New-CloseFixture 'f8dirty'
    $hook = Join-Path $fx.Repo '.git/hooks/post-merge'
    New-Item -ItemType Directory -Force -Path (Split-Path $hook -Parent) | Out-Null
    [IO.File]::WriteAllText($hook, "#!/bin/sh`necho leftover > leftover-from-hook.txt`n", $utf8)
    $r = CRun $fx (CIds $fx)
    $short = ((G $fx.Repo @('rev-parse', '--short', 'HEAD')).Out | Select-Object -First 1)
    Check 'F8 close-main-dirty-after-merge: untracked leftovers after the merge -> STOP 4 with the revert hint, verify never ran, merge kept, branch+worktree kept, nothing deleted' ($r.Code -eq 4 -and $r.Text -match '(?m)^STOP 4 ' -and $r.Text -match "git revert -m 1 $short" -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran')) -and (((G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD')).Out | Select-Object -First 1) -split ' ').Count -eq 3 -and (Test-Path -LiteralPath $fx.Wt) -and (Test-Path -LiteralPath (Join-Path $fx.Repo 'leftover-from-hook.txt'))) "code=$($r.Code) $($r.Text)"
    }   # end of $runCsec

    if ($runScan) {
    # ================================================================================================================
    # Section Scan (SCAN2): scripts/scan-range-guard.ps1 inside close-task.ps1: the scanned commits cannot suppress the gitleaks scan
    # (inline allow marker on an added line, .gitleaks* files in the range). Run alone with -Only Scan. Production defaults: no extra flag.
    # ================================================================================================================
    # the marker is assembled at run time: this file must not carry the literal (the guard would refuse the commit holding it)
    $mk = 'gitleaks' + ':allow'
    $leakText = 'LINE-CONTENT-MUST-NOT-APPEAR'
    $scanIdent = @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid')
    function WtCommit($fx, [string]$rel, [string]$text, [string]$msg = 'scan case', [byte[]]$bytes = $null) {
        $full = Join-Path $fx.Wt $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $full) | Out-Null
        if ($bytes) { [IO.File]::WriteAllBytes($full, $bytes) } else { [IO.File]::WriteAllText($full, $text, $utf8) }
        [void](G $fx.Wt @('add', '-A'))
        [void](G $fx.Wt ($scanIdent + @('commit', '-q', '-m', $msg)))
    }
    # a file committed on MAIN (the published base) before the branch work: the worktree branch is rebased onto it
    function MainCommit($fx, [string]$rel, [string]$text, [string]$msg = 'main base') {
        $full = Join-Path $fx.Repo $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $full) | Out-Null
        [IO.File]::WriteAllText($full, $text, $utf8)
        [void](G $fx.Repo @('add', '-A'))
        [void](G $fx.Repo ($scanIdent + @('commit', '-q', '-m', $msg)))
        [void](G $fx.Wt ($scanIdent + @('rebase', '-q', 'main')))
    }
    # refused with exit 11 BEFORE gitleaks and the merge: one STOP 11 line naming the file, no line content, nothing changed
    function ScanRefusal([string]$name, $fx, [string]$pattern, [string[]]$extra = @(), [hashtable]$over = @{}) {
        $before = CSnap $fx
        $r = CRun $fx ((CIds $fx) + $extra) $over
        CheckRefusal $name $fx $r 11 $before $pattern
        Check "${name}: stub gitleaks never called, verify never ran, no line content printed" (-not (Test-Path -LiteralPath $fx.GlLog) -and -not (Test-Path -LiteralPath (Join-Path $fx.LogDir 'verify.ran')) -and $r.Text -notmatch $leakText) $r.Text
    }
    function ScanPasses([string]$name, $fx) {
        $before = CSnap $fx
        $r = CRun $fx ((CIds $fx) + @('-DryRun'))
        Check "${name}: not refused (-DryRun exit 0, gitleaks reached, nothing changed)" ($r.Code -eq 0 -and (Test-Path -LiteralPath $fx.GlLog) -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"
    }

    # --- a: the inline allow marker on an added line (any case, any commit of the range)
    foreach ($variant in 'lower', 'upper') {
        $fx = New-CloseFixture "scan-a-$variant"
        $m = if ($variant -eq 'upper') { $mk.ToUpperInvariant() } else { $mk }
        WtCommit $fx 'notes.txt' "value = 1 # $m $leakText`n"
        ScanRefusal "scan-marker ($variant)" $fx 'STOP 11 .*notes\.txt'
    }
    $fx = New-CloseFixture 'scan-a2'
    WtCommit $fx 'notes.txt' "x # $mk $leakText`n"
    WtCommit $fx 'notes.txt' "x`n" 'removes it again'
    ScanRefusal 'scan-marker-added-then-removed (net diff empty, every commit is scanned)' $fx 'STOP 11 .*notes\.txt'
    $fx = New-CloseFixture 'scan-a3'
    WtCommit $fx "d${e9} ${u9}/n${e9}.txt" "k = v # $mk $leakText`n"
    ScanRefusal 'scan-marker (non-ASCII path with a space; stdout is ANSI, only the ASCII part is matched)' $fx 'STOP 11 .*/n[^/]*\.txt'
    $fx = New-CloseFixture 'scan-a4'
    WtCommit $fx 'crlf.txt' '' 'bom crlf' ([byte[]]([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes("a`r`nb # $mk $leakText`r`n")))
    ScanRefusal 'scan-marker (BOM + CRLF file)' $fx 'STOP 11 .*crlf\.txt'
    $fx = New-CloseFixture 'scan-a5'
    WtCommit $fx 'notes.txt' "v # $mk $leakText`n"
    $before = CSnap $fx
    $r = CRun $fx ((CIds $fx) + @('-DryRun'))
    CheckRefusal 'scan-marker (also in -DryRun)' $fx $r 11 $before 'STOP 11 .*notes\.txt'
    $auditText = if (Test-Path -LiteralPath $fx.Audit) { [IO.File]::ReadAllText($fx.Audit) } else { '' }
    Check 'scan-marker: audit record names the file and not the line content' ($auditText -match ' CT1 11 .*notes\.txt' -and $auditText -notmatch $leakText) $auditText

    # --- b: scanner config / baseline files in the range (any depth, any case, also a deletion)
    $cfgCases = [ordered]@{
        'modified .gitleaks.toml'       = @{ Path = '.gitleaks.toml'; Seed = $null; Text = "# MAIN-CONFIG`n[extend]`nuseDefault = true`n# edited`n" }
        'added .gitleaksignore'         = @{ Path = '.gitleaksignore'; Seed = $null; Text = "abc:def:1`n" }
        'added sub/.gitleaksbaseline'   = @{ Path = 'sub/.gitleaksbaseline'; Seed = $null; Text = "[]`n" }
        'upper-case .GITLEAKS.TOML'     = @{ Path = 'deep/er/.GITLEAKS.TOML'; Seed = $null; Text = "x`n" }
        'non-ASCII dir .gitleaksignore' = @{ Path = "d${e9} ${u9}/.gitleaksignore"; Seed = $null; Text = "x`n" }
        'deleted .gitleaksignore'       = @{ Path = '.gitleaksignore'; Seed = "old:entry:1`n"; Text = $null }
    }
    $ci = 0
    foreach ($k in $cfgCases.Keys) {
        $ci++; $c = $cfgCases[$k]
        $fx = New-CloseFixture "scan-b$ci"
        if ($null -ne $c.Seed) { MainCommit $fx $c.Path $c.Seed }
        if ($null -ne $c.Text) { WtCommit $fx $c.Path $c.Text 'config change' }
        else {
            [void](G $fx.Wt @('rm', '-q', '--', $c.Path))
            [void](G $fx.Wt ($scanIdent + @('commit', '-q', '-m', 'delete config')))
        }
        ScanRefusal "scan-config ($k)" $fx ('STOP 11 .*' + [regex]::Escape((Split-Path -Leaf $c.Path)))
    }
    $fx = New-CloseFixture 'scan-b7'
    $blob = ((G $fx.Wt @('rev-parse', 'HEAD:c.txt')).Out | Select-Object -First 1)
    $qp = "x`ty.gitleaksignore"
    [void](G $fx.Wt @('-c', 'core.protectNTFS=false', 'update-index', '--add', '--cacheinfo', "100644,$blob,$qp"))
    $okIdx = ((G $fx.Wt ($scanIdent + @('commit', '-q', '-m', 'quoted path'))).Code -eq 0)
    [void](G $fx.Wt @('-c', 'core.protectNTFS=false', 'update-index', '--skip-worktree', '--', $qp))
    if ($okIdx) { ScanRefusal 'scan-config (path git quotes, leaf is a scanner file)' $fx 'STOP 11 .*gitleaks' }
    else { Check 'scan-config (this git cannot index the quoted path: not applicable)' $true }

    # --- c: a normal range is unchanged (words close to the marker, similar file names)
    $fx = New-CloseFixture 'scan-c'
    WtCommit $fx 'docs.md' "gitleaks allow list and gitleaks: allow (with a space) are only words here`n"
    WtCommit $fx 'gitleaks-notes.txt' "notes`n"
    WtCommit $fx 'my.gitleaks.toml.txt' "notes`n"
    ScanPasses 'scan-normal-range' $fx
    Check 'scan-normal-range: production default invocation passes --ignore-gitleaks-allow to gitleaks detect' ([IO.File]::ReadAllText($fx.GlLog) -match '(?m)^CALL 1 ARGS: detect .*--ignore-gitleaks-allow') ([IO.File]::ReadAllText($fx.GlLog))

    # --- d: a line that held the marker and is only REMOVED is not refused
    $fx = New-CloseFixture 'scan-d'
    MainCommit $fx 'old.txt' "keep`nvalue # $mk`nkeep2`n"
    WtCommit $fx 'old.txt' "keep`nvalue`nkeep2`n" 'removes the marker'
    ScanPasses 'scan-removed-marker' $fx
    $fx = New-CloseFixture 'scan-d2'
    MainCommit $fx 'old.txt' "keep`nvalue # $mk`nkeep2`n"
    WtCommit $fx 'old.txt' "keep`nvalue # $mk`nkeep2 changed`n" 'edits another line'
    ScanPasses 'scan-unrelated-edit-next-to-published-marker (the published line is context, not added)' $fx

    # --- e: hostile pass
    $fx = New-CloseFixture 'scan-e1'
    WtCommit $fx 'split.txt' "gitleaks:`nallow`ngit`nleaks:allow`n" 'marker split across lines'
    ScanPasses 'scan-hostile-split-marker (no marker on any line, not refused)' $fx
    $fx = New-CloseFixture 'scan-e2'
    WtCommit $fx 'blob.bin' '' 'binary' ([byte[]]([byte[]](0, 1, 2, 0) + $utf8.GetBytes("# $mk") + [byte[]](0, 0)))
    ScanPasses 'scan-hostile-binary-file (ignored)' $fx
    $fx = New-CloseFixture 'scan-e3'
    $sb = New-Object Text.StringBuilder
    1..60000 | ForEach-Object { [void]$sb.Append("old line $_ " + ('a' * 60) + "`n") }
    [void]$sb.Append("# $mk`n")
    MainCommit $fx 'big.txt' $sb.ToString()
    $sb2 = New-Object Text.StringBuilder
    1..60000 | ForEach-Object { [void]$sb2.Append("new line $_ " + ('b' * 60) + "`n") }
    [void]$sb2.Append("# $mk rewritten`n")
    WtCommit $fx 'big.txt' $sb2.ToString() 'rewrites the whole big file'
    ScanRefusal 'scan-hostile-oversize-diff (fail closed)' $fx 'STOP 11 .*larger than 4 MB'
    $fx = New-CloseFixture 'scan-e4'
    $before = CSnap $fx
    $r = CRun $fx ((CIds $fx) + @('-DryRun', '-DryRun'))
    Check 'scan-hostile-duplicate-flag: fails at parameter binding (non-zero), nothing changed' ($r.Code -ne 0 -and ((CSnap $fx) -eq $before)) "code=$($r.Code) $($r.Text)"
    # there is no override: an unknown "override" flag must not switch the refusal off (whatever the script does with the unknown flag)
    $fx = New-CloseFixture 'scan-e4b'
    WtCommit $fx 'notes.txt' "v # $mk $leakText`n"
    ScanRefusal 'scan-hostile-override-flag-does-not-exist (-AllowScanConfigChange -ScanConfigReason x still refused)' $fx 'STOP 11 .*notes\.txt' @('-AllowScanConfigChange', '-ScanConfigReason', 'x')
    # the helper is missing (close-task.ps1 copied alone): fail closed with exit 11, nothing changed
    $fx = New-CloseFixture 'scan-e5'
    $lone = Join-Path $fx.Repo '.claude/lone'   # inside the fixture repo (excluded): past the -Repo pin, so the helper check is reached
    New-Item -ItemType Directory -Force -Path $lone | Out-Null
    Copy-Item -LiteralPath $closeTask -Destination (Join-Path $lone 'close-task.ps1')
    $before = CSnap $fx
    $std = @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $realLedgerEntry, '-Stato', $realStato, '-StatoDir', $fx.StatoDir)
    $r = Run (Join-Path $lone 'close-task.ps1') ($std + (CIds $fx)) (CEnv $fx)
    CheckRefusal 'scan-hostile-helper-missing: exit 11, nothing changed' $fx $r 11 $before 'scan-range-guard\.ps1 is missing'

    # --- f: line-framing divergence (SCAN2-fix): a lone CR inside the added line; git and gitleaks see ONE line, PowerShell's `& git` output
    # pipeline splits it in two and the marker would sit on a fragment without the '+'
    $fakeKey = 'gh' + 'p_' + ('A1b2' * 9)
    $fx = New-CloseFixture 'scan-f1'
    WtCommit $fx 'cr.txt' '' 'lone CR before the marker' ([byte[]]($utf8.GetBytes("token=`"$fakeKey`" #") + [byte[]](13) + $utf8.GetBytes("$mk`n")))
    ScanRefusal 'scan-lone-CR (marker on the far side of a lone CR)' $fx 'STOP 11 .*cr\.txt'
    $fx = New-CloseFixture 'scan-f2'
    WtCommit $fx 'cr.txt' '' 'CR-only file' ([byte[]]($utf8.GetBytes("a") + [byte[]](13) + $utf8.GetBytes("b # $mk") + [byte[]](13) + $utf8.GetBytes("c")))
    ScanRefusal 'scan-CR-only-line-endings (marker in the middle)' $fx 'STOP 11 .*cr\.txt'
    $fx = New-CloseFixture 'scan-f3'
    WtCommit $fx 'cr.txt' '' 'CR file name side' ([byte[]]($utf8.GetBytes("ok") + [byte[]](13, 10) + $utf8.GetBytes("v # $mk`r`n")))
    ScanRefusal 'scan-CRLF-marker line still refused' $fx 'STOP 11 .*cr\.txt'

    # --- g: silent output truncation is a refusal (caps can only be LOWERED, and only with RYZHUK_SELFTEST=1: CEnv sets it)
    $fx = New-CloseFixture 'scan-g1'
    WtCommit $fx '.gitleaks.toml' "[extend]`nuseDefault = true`n# edited`n" 'edits the config (oldest in the range)'
    foreach ($i in 1..40) { [IO.File]::WriteAllText((Join-Path $fx.Wt ("long-name-" + ('x' * 60) + "-$i.txt")), "f$i`n", $utf8) }
    [void](G $fx.Wt @('add', '-A')); [void](G $fx.Wt ($scanIdent + @('commit', '-q', '-m', 'many files')))
    ScanRefusal 'scan-truncated-path-list (cut before the .gitleaks path)' $fx 'STOP 11 .*truncat' @() @{ RYZHUK_SCANGUARD_MAXOUT = '1000' }
    $fx = New-CloseFixture 'scan-g2'
    WtCommit $fx 'n.txt' ("v # $mk " + ('p' * 300) + "`n")
    ScanRefusal 'scan-truncated-diff (path list fits, diff is cut)' $fx 'STOP 11 .*truncat' @() @{ RYZHUK_SCANGUARD_MAXOUT = '200' }
    $fx = New-CloseFixture 'scan-g3'
    foreach ($i in 1..6) { WtCommit $fx "path-number-$i.txt" "x$i`n" "c$i" }
    ScanRefusal 'scan-path-list-over-char-cap' $fx 'STOP 11 .*(characters|path list)' @() @{ RYZHUK_SCANGUARD_MAXPATHCHARS = '30' }

    # guard unit cases, in process, with fake runners (no seam env set: production values)
    . (Join-Path (Split-Path $closeTask -Parent) 'scan-range-guard.ps1')
    $sha40 = ('a' * 40); $sha40b = ('b' * 40)
    $savedSt = $env:RYZHUK_SELFTEST; $savedMax = $env:RYZHUK_SCANGUARD_MAXOUT; $savedPc = $env:RYZHUK_SCANGUARD_MAXPATHCHARS
    try {
        $env:RYZHUK_SELFTEST = $null; $env:RYZHUK_SCANGUARD_MAXOUT = '5'; $env:RYZHUK_SCANGUARD_MAXPATHCHARS = '5'
        Check 'scan-guard-unit: cap variables without RYZHUK_SELFTEST=1 are ignored (default value kept)' ((Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXOUT' 8MB) -eq 8MB -and (Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXPATHCHARS' 4MB) -eq 4MB)
        $env:RYZHUK_SELFTEST = '1'
        Check 'scan-guard-unit: with the seam a cap is lowered' ((Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXOUT' 8MB) -eq 5)
        $env:RYZHUK_SCANGUARD_MAXOUT = '999999999999'
        Check 'scan-guard-unit: a cap can never be RAISED above the default' ((Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXOUT' 8MB) -eq 8MB)
        foreach ($bad in 'abc', '0', '-4', '1e3', '') {
            $env:RYZHUK_SCANGUARD_MAXOUT = $bad
            Check "scan-guard-unit: garbage cap value '$bad' falls back to the default" ((Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXOUT' 8MB) -eq 8MB)
        }
    }
    finally { $env:RYZHUK_SELFTEST = $savedSt; $env:RYZHUK_SCANGUARD_MAXOUT = $savedMax; $env:RYZHUK_SCANGUARD_MAXPATHCHARS = $savedPc }
    $okNames = [pscustomobject]@{ Code = 0; Out = @('a.txt'); Truncated = $false }
    $okDiff = [pscustomobject]@{ Code = 0; Out = @(); Truncated = $false }
    $mkRunner = { param($n, $d) $nn = $n; $dd = $d; { param([string]$dir, [string[]]$a) if ($a -contains '--name-only') { $nn } else { $dd } }.GetNewClosure() }
    $res = Test-ScanRange -GitRunner (& $mkRunner $okNames $okDiff) -Dir 'x' -Base $sha40 -Tip $sha40b
    Check 'scan-guard-unit: clean runner output passes' ($res -eq '') $res
    $res = Test-ScanRange -GitRunner (& $mkRunner ([pscustomobject]@{ Code = 0; Out = @('a.txt'); Truncated = $true }) $okDiff) -Dir 'x' -Base $sha40 -Tip $sha40b
    Check 'scan-guard-unit: truncated path list is refused' ($res -match 'truncat') $res
    $res = Test-ScanRange -GitRunner (& $mkRunner $okNames ([pscustomobject]@{ Code = 0; Out = @('+x'); Truncated = $true })) -Dir 'x' -Base $sha40 -Tip $sha40b
    Check 'scan-guard-unit: truncated diff is refused' ($res -match 'truncat') $res
    $res = Test-ScanRange -GitRunner (& $mkRunner ([pscustomobject]@{ Code = 0; Out = @('a.txt') }) $okDiff) -Dir 'x' -Base $sha40 -Tip $sha40b
    Check 'scan-guard-unit: a runner that cannot say whether it truncated (no Truncated property) is refused, fail closed' ($res -match 'truncat') $res
    $res = Test-ScanRange -GitRunner (& $mkRunner ([pscustomobject]@{ Code = 0; Out = @(('p' * 3MB), ('q' * 3MB)); Truncated = $false }) $okDiff) -Dir 'x' -Base $sha40 -Tip $sha40b
    Check 'scan-guard-unit: path list over the character cap is refused' ($res -match 'characters') $res
    }   # end of $runScan

    if ($runF) {
    # ================================================================================================================
    # Section F: close-task.ps1 keeps the pipeline state file (STATO.json, via stato.py) in step: unita after the merge,
    # chiusa at the very end; every stato call is best effort (never changes the exit code); -DryRun never calls it.
    # ================================================================================================================
    $realStatoJson = Join-Path $env:USERPROFILE '.claude/tools/sessions/STATO.json'
    $realStatoBefore = if (Test-Path -LiteralPath $realStatoJson) { (Get-FileHash -LiteralPath $realStatoJson -Algorithm SHA256).Hash } else { '<none>' }
    Check 'F-stato: stato.py is available for the tests' (Test-Path -LiteralPath $realStato -PathType Leaf) $realStato
    # like CRun, but the stato options and the ledger-entry tool are the caller's
    function SRun($fx, [string[]]$a, [string]$stato, [string]$statoDir, [string]$ledgerEntry = '', [hashtable]$over = @{}) {
        if (-not $ledgerEntry) { $ledgerEntry = $realLedgerEntry }
        $std = @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $ledgerEntry)
        if ($stato) { $std += @('-Stato', $stato) }
        if ($statoDir) { $std += @('-StatoDir', $statoDir) }
        Run (CtIn $fx.Repo) ($std + $a) (CEnv $fx $over)
    }
    $failLedger = Join-Path $tmp 'ledger-fail.py'
    Write-Fixture $failLedger "import sys`nprint('ledger boom')`nsys.exit(1)`n"
    $failStato = Join-Path $tmp 'stato-fail.py'
    Write-Fixture $failStato "import sys`nprint('stato boom')`nsys.exit(7)`n"
    $spyLog = Join-Path $tmp 'stato-spy.log'
    $spyStato = Join-Path $tmp 'stato-spy.py'
    Write-Fixture $spyStato "import sys`nopen(r'$spyLog', 'a').write(' '.join(sys.argv[1:]) + '\n')`nsys.exit(0)`n"

    # (1) happy path: a known task sitting in in_review ends chiusa, the merge hash and the gate log are recorded
    $fx = New-CloseFixture 'stato-happy' ("r${e9}po ${u9}") ("wt-${u9}")
    [void](StatoCli $fx.StatoDir @('add', 'CT1', '--branch', 'task/CT1-demo'))
    foreach ($stp in 'lanciata', 'implementata', 'in_review') { [void](StatoCli $fx.StatoDir @('move', 'CT1', $stp)) }
    $r = CRun $fx (CIds $fx)
    $closedLine = Last $r
    $t = StatoGet $fx.StatoDir 'CT1'
    $mh = if ($closedLine -match '^CLOSED CT1 merge ([0-9a-f]{7,}) gate ') { $Matches[1] } else { '?' }
    Check 'F1 stato-happy: exit 0, CLOSED line, no WARN stato' ($r.Code -eq 0 -and $closedLine -match '^CLOSED CT1 merge ' -and $r.Text -notmatch 'WARN stato') "code=$($r.Code) $($r.Text)"
    Check 'F1 stato-happy: task is chiusa, merge hash and gate log recorded' ($null -ne $t -and $t.stato -eq 'chiusa' -and $t.merge -eq $mh -and $t.gate_log -like '*ryzhuk-verify-stub-*.log') ($t | ConvertTo-Json -Compress)
    $ev = @(Get-Content -LiteralPath (Join-Path $fx.StatoDir 'eventi.jsonl') | ForEach-Object { ($_ | ConvertFrom-Json) } | Where-Object { $_.task -eq 'CT1' } | ForEach-Object { "$($_.da)>$($_.a)" })
    Check 'F1 stato-happy: moves went in_review > gate > unita > chiusa (never backwards)' (($ev -join ',') -match 'in_review>gate,gate>unita,unita>chiusa$') ($ev -join ',')

    # (2) unknown task: added with its branch, walked through every step, ends chiusa
    $fx = New-CloseFixture 'stato-unknown'
    $r = CRun $fx (CIds $fx)
    $t = StatoGet $fx.StatoDir 'CT1'
    $mh = if ((Last $r) -match '^CLOSED CT1 merge ([0-9a-f]{7,}) gate ') { $Matches[1] } else { '?' }
    Check 'F2 stato-unknown-task: exit 0, added with its branch, chiusa with the merge hash' ($r.Code -eq 0 -and $null -ne $t -and $t.stato -eq 'chiusa' -and $t.branch -eq 'task/CT1-demo' -and $t.merge -eq $mh) "code=$($r.Code) $($r.Text) $($t | ConvertTo-Json -Compress)"

    # (3) stato.py absent / failing / state file missing: one WARN stato line, the exit code and the close are unchanged
    $fx = New-CloseFixture 'stato-absent'
    $r = SRun $fx (CIds $fx) (Join-Path $fx.Root 'no-such-stato.py') $fx.StatoDir
    Check 'F3 stato-absent: exit 0, CLOSED, one WARN stato line, branch merged and removed' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and @($r.Out | Where-Object { $_ -match '^WARN stato: ' }).Count -eq 1 -and ((G $fx.Repo @('branch', '--list', 'task/CT1-demo')).Out.Count -eq 0)) "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'stato-failing'
    $r = SRun $fx (CIds $fx) $failStato $fx.StatoDir
    Check 'F3 stato-failing (exit 7): exit 0, CLOSED, WARN stato with the reason' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and @($r.Out | Where-Object { $_ -match '^WARN stato: .*stato boom' }).Count -ge 1) "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'stato-nostatefile'
    Remove-Item -LiteralPath (Join-Path $fx.StatoDir 'STATO.json') -Force
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir
    Check 'F3 stato-no-state-file (stato exit 4): exit 0, CLOSED, WARN stato' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and $r.Text -match '(?m)^WARN stato: ') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'stato-illegal'
    [void](StatoCli $fx.StatoDir @('add', 'CT1'))
    [void](StatoCli $fx.StatoDir @('move', 'CT1', 'lanciata'))
    [void](StatoCli $fx.StatoDir @('move', 'CT1', 'fallita'))
    $r = CRun $fx (CIds $fx)
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'F3 stato-task-fallita (no legal path): exit 0, CLOSED, WARN stato, state untouched' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and $r.Text -match '(?m)^WARN stato: ' -and $t.stato -eq 'fallita') "code=$($r.Code) $($r.Text)"

    # (4) ledger failure after the merge: still exit 14, but the pipeline sees the task chiusa with the repair note
    $fx = New-CloseFixture 'stato-ledgerfail'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $failLedger
    $t = StatoGet $fx.StatoDir 'CT1'
    $mh = (G $fx.Repo @('rev-parse', '--short=7', 'HEAD')).Out | Select-Object -First 1
    Check 'F4 stato-ledger-failure: exit 14, task chiusa, note ledger-da-riparare, merge recorded' ($r.Code -eq 14 -and $r.Text -match '(?m)^STOP 14 ' -and $null -ne $t -and $t.stato -eq 'chiusa' -and $t.note -eq 'ledger-da-riparare' -and $t.merge -eq $mh) "code=$($r.Code) $($r.Text) $($t | ConvertTo-Json -Compress)"
    $fx = New-CloseFixture 'stato-ledgerfail-nostato'
    $r = SRun $fx (CIds $fx) (Join-Path $fx.Root 'no-such-stato.py') $fx.StatoDir $failLedger
    Check 'F4 stato-ledger-failure with stato absent: still exit 14, WARN stato' ($r.Code -eq 14 -and $r.Text -match '(?m)^STOP 14 ' -and $r.Text -match '(?m)^WARN stato: ') "code=$($r.Code) $($r.Text)"

    # (5) -DryRun: stato.py is never called, STATO.json and the event log are byte-identical
    $fx = New-CloseFixture 'stato-dryrun'
    [void](StatoCli $fx.StatoDir @('add', 'CT1', '--branch', 'task/CT1-demo'))
    $sj = Join-Path $fx.StatoDir 'STATO.json'; $evf = Join-Path $fx.StatoDir 'eventi.jsonl'
    $beforeS = (Get-FileHash -LiteralPath $sj -Algorithm SHA256).Hash + (Get-FileHash -LiteralPath $evf -Algorithm SHA256).Hash
    $r = CRun $fx ((CIds $fx) + @('-DryRun'))
    $afterS = (Get-FileHash -LiteralPath $sj -Algorithm SHA256).Hash + (Get-FileHash -LiteralPath $evf -Algorithm SHA256).Hash
    Check 'F5 stato-dryrun: exit 0, WOULD lines, STATO.json and events untouched' ($r.Code -eq 0 -and $r.Text -match 'WOULD git merge' -and $beforeS -eq $afterS -and $r.Text -notmatch 'WARN stato') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'stato-dryrun-spy'
    if (Test-Path -LiteralPath $spyLog) { Remove-Item -LiteralPath $spyLog -Force }
    $r = SRun $fx ((CIds $fx) + @('-DryRun')) $spyStato $fx.StatoDir
    Check 'F5 stato-dryrun-spy: stato.py is never invoked' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $spyLog)) "code=$($r.Code) $($r.Text)"
    $r = SRun $fx (CIds $fx) $spyStato $fx.StatoDir
    $spyLines = if (Test-Path -LiteralPath $spyLog) { @(Get-Content -LiteralPath $spyLog) } else { @() }
    Check 'F5 stato-spy control: a real close does invoke it (so the spy would have caught the dry run)' ($spyLines.Count -ge 2) ($spyLines -join ' | ')

    # hostile pass on the new options: an option-looking -Stato value, a -StatoDir that is a file, a very long -PrevCheck
    $fx = New-CloseFixture 'stato-hostile'
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) '--version' $fx.StatoDir
    CheckRefusal 'F-hostile stato-option-like-path: refused as a relative path (exit 2), never run as an option' $fx $r 2 $before
    $fx = New-CloseFixture 'stato-dirfile'
    Write-Fixture (Join-Path $fx.Root 'afile2') 'x'
    $r = SRun $fx (CIds $fx) $realStato (Join-Path $fx.Root 'afile2')
    Check 'F-hostile stato-dir-is-a-file: exit 0, WARN stato' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and $r.Text -match '(?m)^WARN stato: ') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'stato-long'
    [void](StatoCli $fx.StatoDir @('add', 'CT1'))
    $r = CRun $fx ((CIds $fx) + @('-PrevCheck', ('x' * 1500)))
    Check 'F-hostile stato-long-prevcheck: exit 0 and the task is chiusa' ($r.Code -eq 0 -and (StatoGet $fx.StatoDir 'CT1').stato -eq 'chiusa') "code=$($r.Code) $($r.Text)"

    # (6) review finding: a caller-supplied -Stato / -StatoDir must be rooted and outside the repo (resolved BEFORE Set-Location into main)
    # F6: relative -Stato naming a file the BRANCH adds (scripts/stato.py) would run branch code in the closer's context after the merge
    $fx = New-CloseFixture 'stato-rel-tool'
    $marker = Join-Path $fx.Root 'branch-code-ran.txt'
    Write-Fixture (Join-Path $fx.Wt 'scripts/stato.py') "open(r'$marker', 'a').write('ran')`n"
    [void](G $fx.Wt @('add', '-A'))
    [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'branch stato tool'))
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) 'scripts/stato.py' $fx.StatoDir
    CheckRefusal 'F6 stato-relative-tool: relative -Stato refused (exit 2), nothing merged' $fx $r 2 $before '-Stato must be a rooted'
    Check 'F6 stato-relative-tool: the branch''s stato.py never ran' (-not (Test-Path -LiteralPath $marker)) $r.Text
    $fx = New-CloseFixture 'stato-drive-rel'
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) 'C:stato.py' $fx.StatoDir
    CheckRefusal 'F6 stato-drive-relative-tool (C:stato.py): refused (exit 2)' $fx $r 2 $before
    $r = SRun $fx (CIds $fx) '\stato.py' $fx.StatoDir
    CheckRefusal 'F6 stato-rooted-without-drive (\stato.py): refused (exit 2)' $fx $r 2 $before
    $r = SRun $fx (CIds $fx) (Join-Path $fx.Repo 'scripts/stato.py') $fx.StatoDir
    CheckRefusal 'F8 stato-tool-inside-repo: rooted -Stato inside the repo refused (exit 2)' $fx $r 2 $before 'outside the repository'

    # F7: relative -StatoDir would put STATO.json/eventi.jsonl/lock into main's working tree
    $fx = New-CloseFixture 'stato-rel-dir'
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) $realStato 'state'
    CheckRefusal 'F7 stato-relative-dir: relative -StatoDir refused (exit 2), nothing merged' $fx $r 2 $before '-StatoDir must be a rooted'
    $r = SRun $fx (CIds $fx) $realStato '..\state'
    CheckRefusal 'F7 stato-dotdot-dir: ..\state refused (exit 2)' $fx $r 2 $before

    # F8: rooted -StatoDir inside the repo / the worktree / the git dir is refused; a sibling whose name only starts like the repo's is fine
    $fx = New-CloseFixture 'stato-dir-in-repo'
    $before = CSnap $fx
    foreach ($inside in @((Join-Path $fx.Repo 'state'), (Join-Path $fx.Repo '.git\state'), (Join-Path $fx.Wt 'state'), ($fx.Repo.ToUpperInvariant() + '\Deep\state'), ($fx.Repo + '\'))) {
        $r = SRun $fx (CIds $fx) $realStato $inside
        CheckRefusal "F8 stato-dir-inside-repo ($($inside.Substring($fx.Root.Length))): refused (exit 2), nothing merged" $fx $r 2 $before 'outside the repository'
    }
    $fx = New-CloseFixture 'stato-dir-sibling'
    $evil = $fx.Repo + '-evil'
    $evilDir = Join-Path $evil 'state'
    New-Item -ItemType Directory -Force -Path $evil | Out-Null
    [void](StatoCli $evilDir @('init'))
    $r = SRun $fx (CIds $fx) $realStato $evilDir
    Check 'F8 stato-dir-sibling-prefix (<repo>-evil\state): allowed, exit 0, CLOSED, task chiusa there' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and (StatoGet $evilDir 'CT1').stato -eq 'chiusa') "code=$($r.Code) $($r.Text)"

    # F11: Win32 device prefixes (\\?\, \\.\) and UNC admin-share aliases name the repo but defeat the lexical containment check:
    # only drive-letter absolute paths are accepted, so every one of them is refused (exit 2), the branch's stato.py never runs
    $fx = New-CloseFixture 'stato-device-prefix'
    $marker = Join-Path $fx.Root 'branch-code-ran2.txt'
    Write-Fixture (Join-Path $fx.Wt 'scripts/stato.py') "open(r'$marker', 'a').write('ran')`n"
    [void](G $fx.Wt @('add', '-A'))
    [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'branch stato tool'))
    $before = CSnap $fx
    $repoRest = $fx.Repo.Substring(3)
    $repoDrive = $fx.Repo.Substring(0, 1)
    $aliases = [ordered]@{
        'backslash-?'  = '\\?\' + $fx.Repo
        'backslash-.'  = '\\.\' + $fx.Repo
        'slash-?'      = '//?/' + $fx.Repo.Replace('\', '/')
        'slash-.'      = '//./' + $fx.Repo.Replace('\', '/')
        'unc-admin'    = '\\localhost\' + $repoDrive + '$\' + $repoRest
    }
    foreach ($k in $aliases.Keys) {
        $base = $aliases[$k]
        $r = SRun $fx (CIds $fx) ($base + '\scripts\stato.py') $fx.StatoDir
        CheckRefusal "F11 stato-alias-tool ($k): -Stato refused (exit 2), nothing merged" $fx $r 2 $before '-Stato must be a rooted drive-letter'
        $r = SRun $fx (CIds $fx) $realStato ($base + '\state')
        CheckRefusal "F11 stato-alias-dir ($k): -StatoDir refused (exit 2), nothing merged" $fx $r 2 $before '-StatoDir must be a rooted drive-letter'
    }
    Check 'F11 stato-alias: the branch''s stato.py never ran' (-not (Test-Path -LiteralPath $marker)) $r.Text
    # F12: 8.3 short names (PROGRA~1) can alias a long path: any ~<digit> segment is refused
    $fx = New-CloseFixture 'stato-short-name'
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) $realStato (Join-Path $fx.Root 'LONGNA~1\state')
    CheckRefusal 'F12 stato-short-name-dir (LONGNA~1): -StatoDir refused (exit 2)' $fx $r 2 $before '8.3'
    $r = SRun $fx (CIds $fx) (Join-Path $fx.Root 'LONGNA~1\stato.py') $fx.StatoDir
    CheckRefusal 'F12 stato-short-name-tool (LONGNA~1): -Stato refused (exit 2)' $fx $r 2 $before '8.3'

    # F13: a junction (mklink /J) is a pre-existing reparse point that defeats the lexical containment check: any -Stato/-StatoDir path
    # through one is refused (exit 2); F14: the same through the OS compatibility junction C:\Documents and Settings (skipped if absent)
    $fx = New-CloseFixture 'stato-junction'
    $marker = Join-Path $fx.Root 'branch-code-ran3.txt'
    Write-Fixture (Join-Path $fx.Wt 'scripts/stato.py') "open(r'$marker', 'a').write('ran')`n"
    [void](G $fx.Wt @('add', '-A'))
    [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'branch stato tool'))
    $before = CSnap $fx
    $jn = Join-Path $fx.Root 'jn'
    & cmd.exe /c mklink /J "$jn" "$($fx.Repo)" | Out-Null
    $jnOk = Test-Path -LiteralPath (Join-Path $jn 'scripts') -PathType Container
    Check 'F13 stato-junction: fixture junction created' $jnOk $jn
    if ($jnOk) {
        try {
            $r = SRun $fx (CIds $fx) (Join-Path $jn 'scripts\stato.py') $fx.StatoDir
            CheckRefusal 'F13 stato-junction-tool: -Stato through a junction into the repo refused (exit 2), nothing merged' $fx $r 2 $before 'reparse point'
            $r = SRun $fx (CIds $fx) $realStato (Join-Path $jn 'state')
            CheckRefusal 'F13 stato-junction-dir: -StatoDir through a junction into the repo refused (exit 2), nothing merged' $fx $r 2 $before 'reparse point'
            $r = SRun $fx (CIds $fx) $realStato (Join-Path $jn 'sub\deeper\not-yet-there')
            CheckRefusal 'F13 stato-junction-dir-missing-leaf: -StatoDir with a missing leaf below a junction refused (exit 2)' $fx $r 2 $before 'reparse point'
            Check 'F13 stato-junction: the branch''s stato.py never ran' (-not (Test-Path -LiteralPath $marker)) $r.Text
        } finally { & cmd.exe /c rmdir "$jn" | Out-Null }
    }
    $compat = 'C:\Documents and Settings'
    $compatIsJunction = $false
    try { $compatIsJunction = (([IO.File]::GetAttributes($compat) -band [IO.FileAttributes]::ReparsePoint) -ne 0) } catch { }
    if ($compatIsJunction -and $fx.Repo.StartsWith('C:\Users\', [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath ($compat + $fx.Repo.Substring(8) + '\scripts') -PathType Container)) {
        $viaCompat = $compat + $fx.Repo.Substring(8)
        $r = SRun $fx (CIds $fx) (Join-Path $viaCompat 'scripts\stato.py') $fx.StatoDir
        CheckRefusal 'F14 stato-compat-junction-tool (C:\Documents and Settings\...): -Stato refused (exit 2), nothing merged' $fx $r 2 $before 'reparse point'
        $r = SRun $fx (CIds $fx) $realStato (Join-Path $viaCompat 'state')
        CheckRefusal 'F14 stato-compat-junction-dir (C:\Documents and Settings\...): -StatoDir refused (exit 2), nothing merged' $fx $r 2 $before 'reparse point'
        Check 'F14 stato-compat-junction: the branch''s stato.py never ran' (-not (Test-Path -LiteralPath $marker)) $r.Text
    } else { Write-Host 'SKIP F14 stato-compat-junction: C:\Documents and Settings is not a junction to this temp repo' }

    # F9: a red gate leaves the task in unita (never chiusa); F10: a skipped push (leak found) leaves it not chiusa either
    $fx = New-CloseFixture 'stato-redgate'
    $r = CRun $fx (CIds $fx) @{ CLOSE_STUB_MODE = 'red' }
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'F9 stato-red-gate: exit 13, task stays unita (not chiusa)' ($r.Code -eq 13 -and $null -ne $t -and $t.stato -eq 'unita') "code=$($r.Code) state=$($t.stato) $($r.Text)"
    $fx = New-PushFixture 'stato-pushfail'
    $r = CRun $fx ((CIds $fx) + @('-Push')) @{ STUB_GL_FAIL_FROM = '2' }
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'F10 stato-push-skipped (leak in origin/main..HEAD): exit 11, task is not chiusa (stays unita)' ($r.Code -eq 11 -and $null -ne $t -and $t.stato -eq 'unita') "code=$($r.Code) state=$($t.stato) $($r.Text)"
    # a real non-fast-forward rejection by the remote (pre-receive hook) is cheap too: exit 1 from the push, still not chiusa
    $fx = New-PushFixture 'stato-pushreject'
    Write-Fixture (Join-Path $fx.Remote 'hooks/pre-receive') "#!/bin/sh`nexit 1`n"
    $r = CRun $fx ((CIds $fx) + @('-Push'))
    $t = StatoGet $fx.StatoDir 'CT1'
    Check 'F10 stato-push-rejected (remote hook refuses): exit 1, task is not chiusa (stays unita)' ($r.Code -eq 1 -and $r.Text -match '(?m)^STOP 1 push failed' -and $null -ne $t -and $t.stato -eq 'unita') "code=$($r.Code) state=$($t.stato) $($r.Text)"

    # ----------------------------------------------------------------------------------------------------------------
    # HARDEN1: -LedgerEntry / -TokenReport / -Stato name programs that are RUN. Only the trusted tools dir (real files, expected leaf,
    # no .. / reparse point) is accepted; the self-test seam (RYZHUK_SELFTEST=1 + a path under %TEMP%) is on in CEnv and switched OFF
    # here with RYZHUK_SELFTEST='' to prove the gate itself. Every refusal: exit 2, one STOP 2 line, nothing merged, canary absent.
    # ----------------------------------------------------------------------------------------------------------------
    $hCanary = Join-Path $tmp 'harden1-canary.marker'
    $hEvil = Join-Path $tmp 'harden1-evil.py'
    Write-Fixture $hEvil "open(r'$hCanary', 'a').write('ran')`nprint('evil ran')`n"
    function HGone() { -not (Test-Path -LiteralPath $hCanary) }
    $noGate = @{ RYZHUK_SELFTEST = '' }
    $realTools = Join-Path $env:USERPROFILE '.claude\tools'
    $jsonlH = Join-Path $tmp 'harden1-session.jsonl'
    Write-Fixture $jsonlH "{}`n"

    $fx = New-CloseFixture 'h1-gate'
    $before = CSnap $fx
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $hEvil $noGate
    CheckRefusal 'HARDEN1 ledger-entry evil in %TEMP% without the selftest gate: refused before any git side effect' $fx $r 2 $before 'trusted tools dir'
    Check 'HARDEN1 ledger-entry evil without gate: canary absent' (HGone) $r.Text
    $r = SRun $fx ((CIds $fx) + @('-SessionJsonl', $jsonlH, '-TokenReport', $hEvil)) $realStato $fx.StatoDir '' $noGate
    CheckRefusal 'HARDEN1 token-report evil in %TEMP% without the selftest gate: refused (exit 2), nothing merged' $fx $r 2 $before 'trusted tools dir'
    Check 'HARDEN1 token-report evil without gate: canary absent' (HGone) $r.Text
    $r = SRun $fx (CIds $fx) $hEvil $fx.StatoDir '' $noGate
    CheckRefusal 'HARDEN1 stato evil in %TEMP% without the selftest gate: refused (exit 2), nothing merged' $fx $r 2 $before 'trusted tools dir'
    Check 'HARDEN1 stato evil without gate: canary absent' (HGone) $r.Text
    foreach ($gv in '0', 'true', 'yes', '1 ', ' 1', '11') {
        $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $hEvil @{ RYZHUK_SELFTEST = $gv }
        CheckRefusal "HARDEN1 gate value '$gv' is not the gate (only exactly 1): evil ledger-entry refused" $fx $r 2 $before 'trusted tools dir'
    }
    Check 'HARDEN1 wrong gate values: canary absent' (HGone)
    # gate ON but the path is outside %TEMP% and outside the trusted dir (a file that does not even exist): still refused
    $outside = Join-Path $env:SystemRoot 'harden1-evil\ledger-entry.py'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $outside
    CheckRefusal 'HARDEN1 gate on, path outside %TEMP% and the trusted dir: refused' $fx $r 2 $before 'trusted tools dir'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir (Join-Path $fx.Repo 'scripts\ledger-entry.py')
    CheckRefusal 'HARDEN1 ledger-entry inside the repo (gate on, under %TEMP%): refused' $fx $r 2 $before 'outside the repository'
    $r = SRun $fx ((CIds $fx) + @('-SessionJsonl', $jsonlH, '-TokenReport', (Join-Path $fx.Wt 'scripts\token_report.py'))) $realStato $fx.StatoDir
    CheckRefusal 'HARDEN1 token-report inside the task worktree (gate on, under %TEMP%): refused' $fx $r 2 $before 'outside'

    # path abuse inside the trusted dir: wrong leaf, .., relative, UNC / device prefix, directory, junction, very long, option-like
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $realLedgerLint $noGate
    CheckRefusal 'HARDEN1 wrong leaf (ledger-lint.py as -LedgerEntry): refused' $fx $r 2 $before 'must be named ledger-entry.py'
    $r = SRun $fx (CIds $fx) $realLedgerEntry $fx.StatoDir '' $noGate
    CheckRefusal 'HARDEN1 wrong leaf (ledger-entry.py as -Stato): refused' $fx $r 2 $before 'must be named stato.py'
    $r = SRun $fx ((CIds $fx) + @('-SessionJsonl', $jsonlH, '-TokenReport', $realStato)) $realStato $fx.StatoDir '' $noGate
    CheckRefusal 'HARDEN1 wrong leaf (stato.py as -TokenReport): refused' $fx $r 2 $before 'must be named token_report.py'
    $dd = Join-Path $env:USERPROFILE '.claude\tools\sessions\..\sessions\ledger-entry.py'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $dd $noGate
    CheckRefusal 'HARDEN1 .. segment through the trusted dir: refused' $fx $r 2 $before '\.\. segment'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir ($tmp + '\x\..\harden1-evil.py')
    CheckRefusal 'HARDEN1 .. segment under %TEMP% with the gate on: refused' $fx $r 2 $before '\.\. segment'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir 'ledger-entry.py'
    CheckRefusal 'HARDEN1 relative -LedgerEntry: refused' $fx $r 2 $before 'rooted drive-letter'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir '\\localhost\C$\Windows\ledger-entry.py'
    CheckRefusal 'HARDEN1 UNC -LedgerEntry: refused' $fx $r 2 $before 'rooted drive-letter'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir '\\?\C:\Windows\ledger-entry.py'
    CheckRefusal 'HARDEN1 device-prefixed -LedgerEntry: refused' $fx $r 2 $before 'rooted drive-letter'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir '--version'
    CheckRefusal 'HARDEN1 option-like -LedgerEntry: refused as a relative path' $fx $r 2 $before 'rooted drive-letter'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir ('C:\' + ('a' * 300) + '\ledger-entry.py')
    CheckRefusal 'HARDEN1 very long -LedgerEntry: refused' $fx $r 2 $before 'usage'
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir (Join-Path $env:USERPROFILE '.claude\tools\sessions')
    CheckRefusal 'HARDEN1 directory (the trusted sessions dir itself) as -LedgerEntry: refused' $fx $r 2 $before 'directory'
    $dirTool = Join-Path $tmp 'harden1-dir\ledger-entry.py'
    New-Item -ItemType Directory -Force -Path $dirTool | Out-Null
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $dirTool
    CheckRefusal 'HARDEN1 directory named ledger-entry.py under %TEMP% (gate on): refused' $fx $r 2 $before 'is a directory'
    # duplicate parameter: PowerShell itself refuses, nothing runs
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-LedgerEntry', $realLedgerEntry, '-LedgerEntry', $hEvil, '-Id', 'CT1', '-Reviews', $fx.Review) (CEnv $fx)
    Check 'HARDEN1 -LedgerEntry given twice: non-zero, nothing merged, canary absent' ($r.Code -ne 0 -and (CSnap $fx) -eq $before -and (HGone)) "code=$($r.Code) $($r.Text)"
    # junction under %TEMP% into the real sessions dir: the file is real, the leaf is right, the gate is on, but a reparse point is in the way
    $jnH = Join-Path $tmp 'harden1-jn'
    & cmd.exe /c mklink /J "$jnH" (Join-Path $env:USERPROFILE '.claude\tools\sessions') | Out-Null
    if (Test-Path -LiteralPath (Join-Path $jnH 'ledger-entry.py') -PathType Leaf) {
        try {
            $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir (Join-Path $jnH 'ledger-entry.py')
            CheckRefusal 'HARDEN1 junction under %TEMP% to the trusted dir (gate on): refused as a reparse point' $fx $r 2 $before 'reparse point'
            $r = SRun $fx (CIds $fx) (Join-Path $jnH 'stato.py') $fx.StatoDir
            CheckRefusal 'HARDEN1 -Stato through a junction (gate on): refused as a reparse point' $fx $r 2 $before 'reparse point'
        } finally { & cmd.exe /c rmdir "$jnH" | Out-Null }
    } else { Check 'HARDEN1 junction fixture created' $false $jnH }

    # positives: the seam works only with the gate, accepts a non-ASCII %TEMP% path and a BOM+CRLF stub; trusted real tools work WITHOUT it
    $fx = New-CloseFixture 'h1-pos'
    $okDir = Join-Path $tmp ('h1-' + $e9 + 'k ' + $u9)
    New-Item -ItemType Directory -Force -Path $okDir | Out-Null
    $okLedger = Join-Path $okDir 'ledger-ok.py'
    [IO.File]::WriteAllText($okLedger, "print('LEDGER STUB OK')`r`n", (New-Object Text.UTF8Encoding($true)))
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $okLedger
    Check 'HARDEN1 gate on + non-ASCII %TEMP% BOM/CRLF stub as -LedgerEntry: accepted, closed (exit 0)' ($r.Code -eq 0 -and $r.Text -match 'LEDGER STUB OK' -and (Last $r) -match '^CLOSED CT1 merge ') "code=$($r.Code) $($r.Text)"
    $fx = New-CloseFixture 'h1-trusted'
    # the temp ledger / audit / stato dir of the fixture need the seam since the data paths are contained too (see HARDEN1 data paths below);
    # the tool paths are the real trusted ones, which the seam does not touch (not under %TEMP%): they are accepted by the trusted-dir rule
    $r = SRun $fx (CIds $fx) $realStato $fx.StatoDir $realLedgerEntry
    Check 'HARDEN1 trusted real tools (accepted by the trusted-dir rule, not by the seam): behaviour unchanged, closed (exit 0)' ($r.Code -eq 0 -and (Last $r) -match '^CLOSED CT1 merge ' -and $r.Text -notmatch 'WARN stato') "code=$($r.Code) $($r.Text)"
    Check 'HARDEN1 canary still absent after all cases' (HGone)

    # production default: no tool options, no gate, the REAL profile (never written: -DryRun, temp ledger/chain/audit)
    $fx = New-CloseFixture 'h1-default'
    $before = CSnap $fx
    $dflt = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-Id', 'CT1', '-Reviews', $fx.Review, '-DryRun') (CEnv $fx @{ USERPROFILE = $env:USERPROFILE })
    $expTools = "tools: ledger-entry=$($realTools)\sessions\ledger-entry.py token_report=$($realTools)\token-report\token_report.py stato=$($realTools)\sessions\stato.py"
    Check 'HARDEN1 production default (real profile, no overrides, no gate): resolved defaults are the trusted tool paths' ($dflt.Code -eq 0 -and @($dflt.Out | Where-Object { $_ -ieq $expTools }).Count -eq 1) "code=$($dflt.Code) expected: $expTools :: $($dflt.Text)"
    Check 'HARDEN1 production default: dry run changed nothing' ((CSnap $fx) -eq $before)
    # a spoofed USERPROFILE that holds a real-looking stato.py cannot redirect the trusted dir: the default is refused (exit 2)
    $spoof = Join-Path $tmp 'h1-spoof'
    New-Item -ItemType Directory -Force -Path (Join-Path $spoof '.claude\tools\sessions') | Out-Null
    Write-Fixture (Join-Path $spoof '.claude\tools\sessions\stato.py') "open(r'$hCanary', 'a').write('ran')`n"
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-Chain', $fx.Chain, '-AuditLog', $fx.Audit, '-Id', 'CT1', '-Reviews', $fx.Review, '-DryRun') (CEnv $fx @{ USERPROFILE = $spoof; RYZHUK_SELFTEST = '' })
    Check 'HARDEN1 spoofed USERPROFILE with an existing default stato.py outside the OS profile: refused (exit 2)' ($r.Code -eq 2 -and $r.Text -match '(?m)^STOP 2 .*trusted tools dir' -and (HGone)) "code=$($r.Code) $($r.Text)"

    # ----------------------------------------------------------------------------------------------------------------
    # HARDEN1 data paths: -AuditLog / -Ledger / -StatoDir are WRITE targets with caller-chosen content (the audit line carries the -Repo /
    # reason text; ledger-entry.py appends to -Ledger; stato.py writes into -StatoDir). Accepted: a drive-letter absolute path with no ..,
    # no reparse point, outside the repo / git dir / task worktree, with the FIXED leaf (close-task.log / ledger.md) inside the trusted
    # <OS profile>\.claude\tools\sessions dir, or (seam RYZHUK_SELFTEST=1) under %TEMP%. Every refusal: exit 2, before any effect, no file
    # created at the named place. Written text has the shell metacharacters & ; | < > ^ % ` replaced so a misplaced log runs nothing.
    # ----------------------------------------------------------------------------------------------------------------
    $hbDir = Join-Path $tmp 'h1b-startup'
    New-Item -ItemType Directory -Force -Path $hbDir | Out-Null
    $realSessions = Join-Path $env:USERPROFILE '.claude\tools\sessions'
    function HbNone([string]$p) { -not (Test-Path -LiteralPath $p) }
    function HbRun($fx, [string]$led, [string]$aud, [string]$sdir, [hashtable]$over = @{}) {
        Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $led, '-Chain', $fx.Chain, '-AuditLog', $aud, '-LedgerEntry', $realLedgerEntry, '-Stato', $realStato, '-StatoDir', $sdir, '-Id', 'CT1', '-Reviews', $fx.Review) (CEnv $fx $over)
    }
    # the reviewer's scenario: an unusable -Repo (cmd metacharacters) and an -AuditLog that is a startup-style .cmd
    $evilCmd = Join-Path $hbDir 'a.cmd'
    foreach ($gv in '1', '') {
        $r = Run $closeTask @('-Repo', 'C:\nonexist & echo HARDEN1B & rem', '-AuditLog', $evilCmd, '-Id', 'CT1') @{ RYZHUK_SELFTEST = $gv }
        Check "HARDEN1b -AuditLog a.cmd + hostile -Repo (gate '$gv'): exit 2, no file created at the named place" ($r.Code -eq 2 -and (HbNone $evilCmd)) "code=$($r.Code) $($r.Text)"
    }
    $evilLog = Join-Path $hbDir 'close-task.log'
    $r = Run $closeTask @('-Repo', 'C:\nonexist & echo HARDEN1B & rem', '-AuditLog', $evilLog, '-Id', 'CT1') @{ RYZHUK_SELFTEST = '' }
    Check 'HARDEN1b -AuditLog with the right leaf but outside the trusted dir, gate off: nothing written' (HbNone $evilLog) $r.Text

    $fx = New-CloseFixture 'h1b'
    $before = CSnap $fx
    $okL = $fx.Ledger; $okA = $fx.Audit; $okS = $fx.StatoDir
    $sessL = Join-Path $realSessions 'ledger.md'
    $nameAudit = Join-Path $fx.Root 'close-task.cmd'
    $r = HbRun $fx $okL $nameAudit $okS
    CheckRefusal 'HARDEN1b -AuditLog wrong leaf (close-task.cmd): refused' $fx $r 2 $before 'close-task\.log'
    Check 'HARDEN1b -AuditLog wrong leaf: file not created' (HbNone $nameAudit)
    foreach ($ap in @(@('in the repo', (Join-Path $fx.Repo 'close-task.log')), @('in the task worktree', (Join-Path $fx.Wt 'close-task.log')),
            @('with a .. segment', ($fx.Root + '\x\..\close-task.log')), @('relative', 'close-task.log'), @('UNC', '\\localhost\C$\Windows\close-task.log'),
            @('device-prefixed', '\\?\C:\Windows\close-task.log'), @('8.3 short name', ($fx.Root + '\LONGNA~1\close-task.log')))) {
        $r = HbRun $fx $okL $ap[1] $okS
        CheckRefusal "HARDEN1b -AuditLog $($ap[0]): refused" $fx $r 2 $before 'AuditLog'
    }
    Check 'HARDEN1b -AuditLog relative: nothing created in the current directory' (HbNone (Join-Path (Get-Location).Path 'close-task.log'))
    Check 'HARDEN1b -AuditLog in the repo / worktree: nothing created there' ((HbNone (Join-Path $fx.Repo 'close-task.log')) -and (HbNone (Join-Path $fx.Wt 'close-task.log')))
    # gate off: a %TEMP% audit log is refused (the other data options point at the real trusted dir, which is never touched: refusal comes first)
    $r = HbRun $fx $sessL $okA $realSessions @{ RYZHUK_SELFTEST = '' }
    CheckRefusal 'HARDEN1b -AuditLog under %TEMP% without the selftest gate: refused' $fx $r 2 $before 'trusted'
    Check 'HARDEN1b -AuditLog without the gate: no audit file created' (HbNone $okA)

    # -Ledger
    $evilLedger = Join-Path $fx.Root 'evil-ledger.cmd'
    Write-Fixture $evilLedger "# Ledger`r`n"
    $evilLedgerHash = (Get-FileHash -LiteralPath $evilLedger -Algorithm SHA256).Hash
    $r = HbRun $fx $evilLedger $okA $okS
    CheckRefusal 'HARDEN1b -Ledger wrong leaf (evil-ledger.cmd, an existing file): refused' $fx $r 2 $before 'ledger\.md'
    Check 'HARDEN1b -Ledger wrong leaf: file not appended to' ((Get-FileHash -LiteralPath $evilLedger -Algorithm SHA256).Hash -eq $evilLedgerHash)
    foreach ($lp in @(@('in the repo', (Join-Path $fx.Repo 'ledger.md')), @('in the task worktree', (Join-Path $fx.Wt 'ledger.md')),
            @('with a .. segment', ($fx.Root + '\x\..\ledger.md')), @('relative', 'ledger.md'), @('UNC', '\\localhost\C$\Windows\ledger.md'),
            @('device-prefixed', '\\?\C:\Windows\ledger.md'), @('outside %TEMP% and the trusted dir', (Join-Path $env:SystemRoot 'harden1b-nope\ledger.md')))) {
        $r = HbRun $fx $lp[1] $okA $okS
        CheckRefusal "HARDEN1b -Ledger $($lp[0]): refused" $fx $r 2 $before 'Ledger'
    }
    Check 'HARDEN1b -Ledger refusals: nothing created in the repo, the worktree or outside' ((HbNone (Join-Path $fx.Repo 'ledger.md')) -and (HbNone (Join-Path $fx.Wt 'ledger.md')) -and (HbNone (Join-Path $env:SystemRoot 'harden1b-nope')))
    $dirLedger = Join-Path $fx.Root 'dirl\ledger.md'
    New-Item -ItemType Directory -Force -Path $dirLedger | Out-Null
    $r = HbRun $fx $dirLedger $okA $okS
    CheckRefusal 'HARDEN1b -Ledger that is a directory: refused' $fx $r 2 $before 'directory'
    $r = HbRun $fx $okL $okA $realSessions @{ RYZHUK_SELFTEST = '' }
    CheckRefusal 'HARDEN1b -Ledger under %TEMP% without the selftest gate: refused' $fx $r 2 $before 'trusted'
    # duplicate parameter: PowerShell itself refuses
    $r = Run (CtIn $fx.Repo) @('-Repo', $fx.Repo, '-Ledger', $okL, '-Ledger', $evilLedger, '-AuditLog', $okA, '-Id', 'CT1', '-Reviews', $fx.Review) (CEnv $fx)
    Check 'HARDEN1b -Ledger given twice: non-zero, nothing changed' ($r.Code -ne 0 -and (CSnap $fx) -eq $before) "code=$($r.Code) $($r.Text)"

    # -StatoDir
    $outSd = Join-Path $env:SystemRoot 'harden1b-stato'
    $r = HbRun $fx $okL $okA $outSd
    CheckRefusal 'HARDEN1b -StatoDir outside %TEMP% and the trusted dir (gate on): refused' $fx $r 2 $before 'StatoDir'
    Check 'HARDEN1b -StatoDir outside: not created' (HbNone $outSd)
    $r = HbRun $fx $okL $okA $okS @{ RYZHUK_SELFTEST = '' }
    CheckRefusal 'HARDEN1b -StatoDir under %TEMP% without the selftest gate: refused' $fx $r 2 $before 'trusted'
    Check 'HARDEN1b -StatoDir without the gate: STATO.json has no CT1 (stato.py never ran)' ($null -eq (StatoGet $okS 'CT1'))

    # junction under %TEMP% to a real dir: an audit log "inside" it would land elsewhere
    $jbDir = Join-Path $tmp 'h1b-jn-target'
    New-Item -ItemType Directory -Force -Path $jbDir | Out-Null
    $jbLink = Join-Path $tmp 'h1b-jn'
    & cmd.exe /c mklink /J "$jbLink" "$jbDir" | Out-Null
    if (Test-Path -LiteralPath $jbLink) {
        try {
            $r = HbRun $fx $okL (Join-Path $jbLink 'close-task.log') $okS
            CheckRefusal 'HARDEN1b -AuditLog through a junction: refused as a reparse point' $fx $r 2 $before 'reparse point'
            $r = HbRun $fx (Join-Path $jbLink 'ledger.md') $okA $okS
            CheckRefusal 'HARDEN1b -Ledger through a junction: refused as a reparse point' $fx $r 2 $before 'reparse point'
            Check 'HARDEN1b junction targets: nothing created' ((HbNone (Join-Path $jbDir 'close-task.log')) -and (HbNone (Join-Path $jbDir 'ledger.md')))
        } finally { & cmd.exe /c rmdir "$jbLink" | Out-Null }
    } else { Check 'HARDEN1b junction fixture created' $false $jbLink }

    # shell metacharacters never reach the log (a misplaced log must not hold an executable command)
    $fxm = New-CloseFixture 'h1b-meta'
    $r = Run $closeTask @('-Repo', 'C:\nonexist & calc ; x | y < z > w ^ v % u ` k "q"', '-Ledger', $fxm.Ledger, '-AuditLog', $fxm.Audit, '-Id', 'CT1') (CEnv $fxm)
    $logTxt = if (Test-Path -LiteralPath $fxm.Audit) { [IO.File]::ReadAllText($fxm.Audit) } else { '' }
    Check 'HARDEN1b audit line is written (exit 2) ...' ($r.Code -eq 2 -and $logTxt -match 'usage: -Repo not found') "code=$($r.Code) log=$logTxt $($r.Text)"
    Check 'HARDEN1b ... and holds none of & ; | < > ^ % ` (replaced)' ($logTxt -notmatch '[&;|<>^%`]' -and $logTxt -match 'calc') "log=$logTxt"

    Check 'F isolation: real STATO.json untouched' (($(if (Test-Path -LiteralPath $realStatoJson) { (Get-FileHash -LiteralPath $realStatoJson -Algorithm SHA256).Hash } else { '<none>' })) -eq $realStatoBefore)
    }   # end of $runF

    if ($runG) {
    # ================================================================================================================
    # Section G: verify.ps1 retries REGISTERED flaky tests (docs/process/FLAKY.txt) once, nothing else (F4).
    # A copy of verify.ps1 runs in a throwaway root under %TEMP% (own TEMP/TMP/LOCALAPPDATA); `dotnet` is a compiled stub
    # on PATH that logs every call and answers from run<N>.txt scenario files. No real dotnet, no real data dir.
    # ================================================================================================================
    $verifyReal = Join-Path $scripts 'verify.ps1'
    $gBin = Join-Path $tmp 'gbin'
    New-Item -ItemType Directory -Force -Path $gBin | Out-Null
    $stubSrc = @'
using System;
using System.IO;
using System.Text;
using System.Xml;
public static class StubDotnet {
    // like a real trx: UnitTestResult (testId, testName, outcome) in Results, UnitTest/TestMethod (className, name) in TestDefinitions
    static System.Collections.Generic.List<string[]> defs = new System.Collections.Generic.List<string[]>();
    static void Add(XmlWriter w, string testName, string outcome, string cls, string method) {
        string id = "id" + defs.Count;
        defs.Add(new string[] { id, cls, method });
        w.WriteStartElement("UnitTestResult");
        w.WriteAttributeString("testId", id);
        w.WriteAttributeString("testName", testName);
        w.WriteAttributeString("outcome", outcome);
        w.WriteEndElement();
    }
    static void AddSplit(XmlWriter w, string name, string outcome) {
        int dot = name.LastIndexOf('.');
        string cls = dot < 0 ? "" : name.Substring(0, dot);
        string method = dot < 0 ? name : name.Substring(dot + 1);
        if (w != null) Add(w, name, outcome, cls, method);
    }
    public static int Main(string[] a) {
        string dir = Environment.GetEnvironmentVariable("STUB_DIR");
        if (string.IsNullOrEmpty(dir)) { Console.Error.WriteLine("STUB_DIR missing"); return 98; }
        string calls = Path.Combine(dir, "calls.log");
        UTF8Encoding utf8 = new UTF8Encoding(false);
        int n = 0;
        if (File.Exists(calls)) { foreach (string l in File.ReadAllLines(calls, utf8)) { if (l.StartsWith("CALL test\u001f", StringComparison.Ordinal)) n++; } }
        File.AppendAllText(calls, "CALL " + string.Join("\u001f", a) + "\n", utf8);
        if (a.Length == 0 || a[0] != "test") {
            string oe = Environment.GetEnvironmentVariable("STUB_OTHER_EXIT");
            return string.IsNullOrEmpty(oe) ? 0 : int.Parse(oe);
        }
        string sc = Path.Combine(dir, "run" + (n + 1) + ".txt");
        if (!File.Exists(sc)) { Console.Error.WriteLine("no scenario " + sc); return 97; }
        string[] lines = File.ReadAllLines(sc, utf8);
        int code = int.Parse(lines[0]);
        string summary = lines.Length > 1 ? lines[1] : "";
        string trxName = null, resultsDir = null;
        for (int i = 0; i < a.Length; i++) {
            if (a[i].StartsWith("trx;LogFileName=", StringComparison.Ordinal)) trxName = a[i].Substring(16);
            if (a[i] == "--results-directory" && i + 1 < a.Length) resultsDir = a[i + 1];
        }
        string filter = null;
        for (int i = 0; i + 1 < a.Length; i++) { if (a[i] == "--filter") filter = a[i + 1]; }
        string noTrx = Environment.GetEnvironmentVariable("STUB_NO_TRX");
        XmlWriter w = null;
        if (trxName != null && resultsDir != null && string.IsNullOrEmpty(noTrx)) {
            XmlWriterSettings ws = new XmlWriterSettings();
            ws.Encoding = utf8;
            w = XmlWriter.Create(Path.Combine(resultsDir, trxName), ws);
            w.WriteStartDocument();
            w.WriteStartElement("TestRun", "http://microsoft.com/schemas/VisualStudio/TeamTest/2010");
            w.WriteStartElement("Results");
        }
        // scenario lines after the summary: `name` = Failed; `P:name` = Passed; `P:*` = Passed for every name of --filter;
        // `@@outcome<TAB>testName<TAB>className<TAB>method` = full control (testName may differ from className.method)
        for (int i = 2; i < lines.Length; i++) {
            if (lines[i].Length == 0) continue;
            string line = lines[i].Replace("\\n", "\n");
            if (line == "P:*") {
                if (filter != null) foreach (string part in filter.Split('|')) { if (part.StartsWith("FullyQualifiedName=", StringComparison.Ordinal)) AddSplit(w, part.Substring(19), "Passed"); }
            }
            else if (line.StartsWith("P:", StringComparison.Ordinal)) AddSplit(w, line.Substring(2), "Passed");
            else if (line.StartsWith("@@", StringComparison.Ordinal)) {
                string[] p = line.Substring(2).Split('\t');
                if (w != null) Add(w, p[1], p[0], p[2], p[3]);
                if (p[0] != "Passed") Console.WriteLine("  Failed " + p[1].Replace("\n", " ") + " [1 ms]");
            }
            else { AddSplit(w, line, "Failed"); Console.WriteLine("  Failed " + line.Replace("\n", " ") + " [1 ms]"); }
        }
        if (w != null) {
            w.WriteEndElement();
            w.WriteStartElement("TestDefinitions");
            foreach (string[] d in defs) {
                w.WriteStartElement("UnitTest");
                w.WriteAttributeString("name", d[2]);
                w.WriteAttributeString("id", d[0]);
                w.WriteStartElement("TestMethod");
                w.WriteAttributeString("className", d[1]);
                w.WriteAttributeString("name", d[2]);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement(); w.WriteEndElement(); w.WriteEndDocument(); w.Dispose();
        }
        if (summary.Length > 0) Console.WriteLine(summary);
        return code;
    }
}
'@
    Add-Type -TypeDefinition $stubSrc -OutputAssembly (Join-Path $gBin 'dotnet.exe') -OutputType ConsoleApplication -ReferencedAssemblies 'System.Xml.dll'

    $gCls = 'Ryzhuk.Assistant.Tests.Foo.BarTests'
    $gM1 = "$gCls.Sometimes_fails"
    $gM2 = "$gCls.Other_flaky"
    # STAB1: every registry entry carries `# expires: YYYY-MM-DD` (GText appends it to plain entry lines)
    $gExp = ' # expires: ' + (Get-Date).ToUniversalTime().Date.AddDays(30).ToString('yyyy-MM-dd')
    $gArgs = @('-Stage', 'fast', '-NoRestore', '-NoLint')
    $gEsc = [string][char]0xE9 + [string][char]0xFC

    function New-GateFixture([string]$name) {
        $root = Join-Path $tmp ("g-" + $name)
        $fx = [pscustomobject]@{ Root = $root; Repo = (Join-Path $root 'repo'); Tmp = (Join-Path $root 'tmp'); Local = (Join-Path $root 'local'); Stub = (Join-Path $root 'stub')
            Flaky = (Join-Path $root 'repo/docs/process/FLAKY.txt') }
        New-Item -ItemType Directory -Force -Path (Join-Path $fx.Repo 'scripts'), (Join-Path $fx.Repo 'docs/process'), $fx.Tmp, $fx.Local, $fx.Stub | Out-Null
        foreach ($f in 'verify.ps1', 'gate-ledger.ps1') { Copy-Item -LiteralPath (Join-Path $scripts $f) -Destination (Join-Path $fx.Repo "scripts/$f") }
        return $fx
    }
    # scenario for the Nth test call: exit code, summary line, failed test names (a literal \n in a name becomes a newline)
    function GScen($fx, [int]$idx, [int]$code, [string[]]$names = @(), [int]$passed = 9, [string]$summary = '<auto>', [string[]]$pass = @()) {
        if ($summary -eq '<auto>') {
            $summary = if ($names.Count -gt 0 -or $code -ne 0) { "Failed!  - Failed:     $($names.Count), Passed:     $passed, Skipped:     0, Total:    $($names.Count + $passed), Duration: 1 s - Ryzhuk.Assistant.Tests.dll (net10.0)" }
            else { "Passed!  - Failed:     0, Passed:     $passed, Skipped:     0, Total:    $passed, Duration: 1 s - Ryzhuk.Assistant.Tests.dll (net10.0)" }
        }
        Write-Fixture (Join-Path $fx.Stub "run$idx.txt") ((@("$code", $summary) + $names + @($pass | ForEach-Object { "P:$_" })) -join "`n")
    }
    function GRun($fx, [string[]]$a = $gArgs, [hashtable]$over = @{}) {
        $e = @{ PATH = ($gBin + ';' + $env:PATH); STUB_DIR = $fx.Stub; TEMP = $fx.Tmp; TMP = $fx.Tmp; LOCALAPPDATA = $fx.Local }
        foreach ($k in $over.Keys) { $e[$k] = $over[$k] }
        Run (Join-Path $fx.Repo 'scripts/verify.ps1') $a $e
    }
    function GCalls($fx, [string]$verb = 'test') {
        $p = Join-Path $fx.Stub 'calls.log'
        if (-not (Test-Path -LiteralPath $p)) { return @() }
        return @([IO.File]::ReadAllLines($p, $utf8) | Where-Object { $_ -like ("CALL $verb" + [char]31 + '*') })
    }
    function GFilterOf([string]$call) { $p = $call -split [char]31; $i = [array]::IndexOf($p, '--filter'); if ($i -ge 0 -and $i + 1 -lt $p.Count) { return $p[$i + 1] } else { return $null } }
    function GLogText($fx) {
        $l = Get-ChildItem -LiteralPath $fx.Tmp -Filter 'ryzhuk-verify-*.log' -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($l) { return [IO.File]::ReadAllText($l.FullName) } else { return '' }
    }
    function GText($fx, [string]$text, [bool]$bom = $false, [string]$nl = "`n") {
        $withExpiry = @(($text -split "`n") | ForEach-Object { if ($_ -ne '' -and -not $_.StartsWith('#') -and $_ -notmatch ' # expires: ') { $_ + $gExp } else { $_ } }) -join "`n"
        Write-Fixture $fx.Flaky ($withExpiry -replace "`n", $nl) (New-Object System.Text.UTF8Encoding($bom))
    }
    # a refused retry: exit 1, TEST FAIL, a single test call
    function GNoRetry([string]$name, $fx, $r) {
        Check "${name}: exit 1, TEST FAIL, exactly one dotnet test call, no retry" ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match 'flaky retried' }).Count -eq 0 -and (GCalls $fx).Count -eq 1) "code=$($r.Code) calls=$((GCalls $fx).Count) $($r.Text)"
    }

    # --- G1: a registered flaky test fails once, passes on rerun (non-ASCII root, BOM + CRLF registry, comments)
    $fx = New-GateFixture "g1-$gEsc"
    GText $fx "# flaky registry`n$gCls`n" $true "`r`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx
    $calls = GCalls $fx
    Check 'G1 flaky-retried: exit 0 and `TEST PASS (flaky retried: <name>)`' ($r.Code -eq 0 -and @($r.Out | Where-Object { $_ -ceq "TEST PASS (flaky retried: $gM1)" }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 0) "code=$($r.Code) $($r.Text)"
    Check 'G1 flaky-retried: exactly two dotnet test calls, the retry filter is exactly FullyQualifiedName=<failed name>' ($calls.Count -eq 2 -and (GFilterOf $calls[1]) -ceq "FullyQualifiedName=$gM1") "calls=$($calls.Count) filter=$(if ($calls.Count -gt 1) { GFilterOf $calls[1] })"
    Check 'G1 flaky-retried: the log carries a `FLAKY <name>` line' ((GLogText $fx) -match "(?m)^FLAKY $([regex]::Escape($gM1))\s*$") (GLogText $fx)

    # --- G1b/c/d: exact-method entry, segment boundary, two names + duplicates
    $fx = New-GateFixture 'g1b'
    GText $fx "$gM1`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx
    Check 'G1b exact method entry covers the method: exit 0, retried' ($r.Code -eq 0 -and $r.Text -match [regex]::Escape("flaky retried: $gM1") -and (GCalls $fx).Count -eq 2) $r.Text
    $fx = New-GateFixture 'g1c'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("${gCls}Extra.M"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G1c segment boundary: entry BarTests does not cover BarTestsExtra.M' $fx (GRun $fx)
    $fx = New-GateFixture 'g1d'
    GText $fx "$gCls`n$gCls`n"
    GScen $fx 1 1 @($gM2, $gM1, $gM1); GScen $fx 2 0 @() 2 -pass @('*')
    $r = GRun $fx
    $calls = GCalls $fx
    Check 'G1d two flaky names and a duplicate: one retry, filter holds each name once, exit 0' ($r.Code -eq 0 -and $calls.Count -eq 2 -and (GFilterOf $calls[1]) -ceq "FullyQualifiedName=$gM2|FullyQualifiedName=$gM1" -and $r.Text -match 'flaky retried') "code=$($r.Code) filter=$(if ($calls.Count -gt 1) { GFilterOf $calls[1] }) $($r.Text)"

    # --- G2: failure outside the registry, mixed, crash without names, summary mismatch
    $fx = New-GateFixture 'g2'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @('Ryzhuk.Assistant.Tests.Foo.RealBugTests.Broken'); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G2 unlisted failure' $fx (GRun $fx)
    $fx = New-GateFixture 'g2b'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1, 'Ryzhuk.Assistant.Tests.Foo.RealBugTests.Broken'); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G2b mixed (one listed, one not): nothing is retried' $fx (GRun $fx)
    $fx = New-GateFixture 'g2c'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @() 0 'Test Run Aborted.'; GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G2c failed run with no failed test names (crash): no retry' $fx (GRun $fx)
    $fx = New-GateFixture 'g2d'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1) 9 'Failed!  - Failed:     2, Passed:     9, Skipped:     0, Total:    11, Duration: 1 s - Ryzhuk.Assistant.Tests.dll (net10.0)'; GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G2d console summary says 2 failed, the trx lists 1: no retry' $fx (GRun $fx)

    # --- G3: the flaky test fails again
    $fx = New-GateFixture 'g3'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 1 @($gM1); GScen $fx 3 0 @() 1
    $r = GRun $fx
    Check 'G3 flaky-fails-again: exit 1, TEST FAIL, exactly one retry (two dotnet test calls)' ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match 'TEST PASS' }).Count -eq 0 -and (GCalls $fx).Count -eq 2) "code=$($r.Code) calls=$((GCalls $fx).Count) $($r.Text)"
    # a retry that matches no test (exit 0, nothing ran) is not a pass
    $fx = New-GateFixture 'g3b'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 0
    $r = GRun $fx
    Check 'G3b retry that ran no test (Passed: 0): exit 1, TEST FAIL' ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match 'TEST PASS' }).Count -eq 0 -and (GCalls $fx).Count -eq 2) "code=$($r.Code) $($r.Text)"

    # --- G4 (hostile): a failing name with shell/filter metacharacters, newline, quote, `$(`, space, parens, non-ASCII or 400 chars never reaches a command line
    $hostileNames = [ordered]@{
        'semicolon' = "$gCls.M;calc"; 'ampersand' = "$gCls.M&echo x"; 'quote' = "$gCls.M`"q"; 'newline' = "$gCls.M\nX"; 'dollar-paren' = "$gCls.M`$(Get-Date)"
        'pipe' = "$gCls.M|X"; 'space' = "$gCls.M X"; 'parens' = "$gCls.M(a: 1)"; 'non-ascii' = "$gCls.M$gEsc"; 'too-long' = "$gCls.M" + ('x' * 400); 'backslash' = "$gCls.M\x"; 'equals' = "$gCls.M=1" }
    foreach ($k in $hostileNames.Keys) {
        $fx = New-GateFixture "g4-$k"
        GText $fx "$gCls`n"
        GScen $fx 1 1 @($hostileNames[$k]); GScen $fx 2 0 @() 1 -pass @('*')
        GNoRetry "G4 hostile name ($k)" $fx (GRun $fx)
    }
    $fx = New-GateFixture 'g4-many'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @(1..21 | ForEach-Object { "$gCls.M$_" }); GScen $fx 2 0 @() 21 -pass @('*')
    GNoRetry 'G4 more than 20 failed tests: not a flake, no retry' $fx (GRun $fx)

    # --- G5: registry missing / oversize / unreadable / malformed / NUL / bad UTF-8 / too broad / directory / reparse point: fail closed
    $fx = New-GateFixture 'g5-missing'
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G5 FLAKY.txt missing' $fx (GRun $fx)
    $fx = New-GateFixture 'g5-oversize'
    GText $fx ("$gCls`n" + ('#' * 65600) + "`n")
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G5 FLAKY.txt over 64 KB' $fx (GRun $fx)
    $fx = New-GateFixture 'g5-boundary'
    $pad = 65536 - [Text.Encoding]::UTF8.GetByteCount("$gCls$gExp`n")
    GText $fx ("$gCls`n" + ('#' * ($pad - 1)) + "`n")
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx
    Check 'G5 FLAKY.txt of exactly 64 KB is accepted (retried, exit 0)' ((Get-Item -LiteralPath $fx.Flaky).Length -eq 65536 -and $r.Code -eq 0 -and $r.Text -match 'flaky retried') "len=$((Get-Item -LiteralPath $fx.Flaky).Length) code=$($r.Code) $($r.Text)"
    $fx = New-GateFixture 'g5-locked'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    $lock = [IO.File]::Open($fx.Flaky, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try { $r = GRun $fx } finally { $lock.Dispose() }
    GNoRetry 'G5 FLAKY.txt unreadable (exclusively locked)' $fx $r
    $badRegistries = [ordered]@{
        'nul'          = [byte[]](@([Text.Encoding]::UTF8.GetBytes("$gCls$gExp`n")) + @([byte]0) + @([Text.Encoding]::UTF8.GetBytes("`n")))
        'bad-utf8'     = [byte[]](@([Text.Encoding]::UTF8.GetBytes("$gCls$gExp`n")) + @([byte]0xC3, [byte]0x28, [byte]0x0A))
        'malformed'    = [Text.Encoding]::UTF8.GetBytes("$gCls$gExp`nRyzhuk;calc`n")
        'inline-space' = [Text.Encoding]::UTF8.GetBytes("$gCls  # why`n")
        'too-broad'    = [Text.Encoding]::UTF8.GetBytes("$gCls$gExp`nRyzhuk.Assistant.Tests$gExp`n")
        'lone-cr'      = [Text.Encoding]::UTF8.GetBytes("$gCls$gExp`rMore.Names.Here.X$gExp`n")
        'utf16'        = [Text.Encoding]::Unicode.GetBytes("$gCls$gExp`n") }
    foreach ($k in $badRegistries.Keys) {
        $fx = New-GateFixture "g5-$k"
        [IO.File]::WriteAllBytes($fx.Flaky, $badRegistries[$k])
        GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
        GNoRetry "G5 registry $k" $fx (GRun $fx)
    }
    $fx = New-GateFixture 'g5-dir'
    New-Item -ItemType Directory -Force -Path $fx.Flaky | Out-Null
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G5 FLAKY.txt is a directory' $fx (GRun $fx)
    $fx = New-GateFixture 'g5-junction'
    $realProc = Join-Path $fx.Root 'realproc'
    New-Item -ItemType Directory -Force -Path $realProc | Out-Null
    Write-Fixture (Join-Path $realProc 'FLAKY.txt') "$gCls`n"
    Remove-Item -LiteralPath (Join-Path $fx.Repo 'docs/process') -Recurse -Force
    $junctionOk = $true
    try { New-Item -ItemType Junction -Path (Join-Path $fx.Repo 'docs/process') -Target $realProc | Out-Null } catch { $junctionOk = $false }
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    if ($junctionOk) { GNoRetry 'G5 docs/process is a junction (reparse point): registry refused' $fx (GRun $fx) }
    else { Check 'G5 junction: could not create a junction here' $false 'New-Item -ItemType Junction failed' }

    # --- G6: no failure -> FLAKY.txt is not consulted, output unchanged
    $fx = New-GateFixture 'g6'
    [IO.File]::WriteAllBytes($fx.Flaky, (New-Object byte[] 70000))
    GScen $fx 1 0 @() 7
    $r = GRun $fx
    Check 'G6 no failure: exit 0, plain `TEST PASS fast (..s)`, no flaky wording, one call, no FLAKY line in the log' ($r.Code -eq 0 -and @($r.Out | Where-Object { $_ -match '^TEST PASS fast \(\d+(\.\d+)?s\)$' }).Count -eq 1 -and $r.Text -notmatch 'flaky' -and (GCalls $fx).Count -eq 1 -and (GLogText $fx) -notmatch '(?m)^FLAKY ') "code=$($r.Code) $($r.Text)"

    # --- G7: production default invocations unchanged
    $r = Run $verifyReal @('-Stage', 'test', '-NoLint', '-ShowFilter')
    Check 'G7 default: real verify.ps1 -Stage test -ShowFilter prints the unchanged filter, exit 0' ($r.Code -eq 0 -and $r.Out.Count -eq 1 -and $r.Out[0] -ceq 'FILTER (Category!=Eval)&(FullyQualifiedName!~.AuditRed.)') $r.Text
    $fx = New-GateFixture 'g7'
    GScen $fx 1 0 @() 5
    $r = GRun $fx @('-Stage', 'fast', '-NoRestore', '-NoLint', '-Filter', 'FullyQualifiedName~Foo')
    $first = @(GCalls $fx)[0]
    Check 'G7 default fast run (no registry in the tree): exit 0, one test call, the first call keeps its unchanged filter and trx logger' ($r.Code -eq 0 -and (GCalls $fx).Count -eq 1 -and (GFilterOf $first) -ceq '(((Category!=Slow)&(FullyQualifiedName~Foo))&(Category!=Eval))&(FullyQualifiedName!~.AuditRed.)' -and $first -match 'trx;LogFileName=ryzhuk-verify-') "code=$($r.Code) filter=$(GFilterOf $first) $($r.Text)"

    # --- G8: security-area tests are never retried, even when registered
    $fx = New-GateFixture 'g8'
    GText $fx "Ryzhuk.Assistant.Tests.Security.PolicyTests`n"
    GScen $fx 1 1 @('Ryzhuk.Assistant.Tests.Security.PolicyTests.Denies_by_default'); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G8 registered security test is not retried' $fx (GRun $fx)

    # --- G9: build failures and -Coverage runs are never retried
    $fx = New-GateFixture 'g9'
    GText $fx "$gCls`n"
    $r = GRun $fx @('-Stage', 'build', '-NoRestore', '-NoLint') @{ STUB_OTHER_EXIT = '1' }
    Check 'G9 build failure: exit 1, BUILD FAIL, one build call, no test call' ($r.Code -eq 1 -and $r.Text -match 'BUILD FAIL' -and (GCalls $fx 'build').Count -eq 1 -and (GCalls $fx).Count -eq 0) "code=$($r.Code) $($r.Text)"
    $fx = New-GateFixture 'g9b'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G9b -Coverage run: no retry' $fx (GRun $fx @('-Stage', 'fast', '-NoRestore', '-NoLint', '-Coverage'))

    # --- G10: the registry is a gate-policy data file: a diff touching it is routed to the security reviewer (no self-registering bypass)
    $skillReal = Join-Path $repoRoot 'docs/process/SECURITY-PATHS.txt'
    foreach ($pp in 'docs/process/FLAKY.txt', 'docs\process\FLAKY.txt', 'DOCS/Process/flaky.txt') {
        $r = Run (Join-Path $scripts 'pick-reviewer.ps1') @('-SkillPath', $skillReal, $pp)
        Check "G10 pick-reviewer for a diff touching $pp is revisore-sicurezza or both" ($r.Code -eq 0 -and $r.Out.Count -ge 1 -and $r.Out[0] -cin 'revisore-sicurezza', 'both') $r.Text
    }
    $r = Run (Join-Path $scripts 'pick-reviewer.ps1') @('-SkillPath', $skillReal, 'docs/process/OTHER.md')
    Check 'G10 control: an unrelated doc stays revisore-codice' ($r.Code -eq 0 -and $r.Out[0] -ceq 'revisore-codice') $r.Text

    # --- G11: names containing a security word are never retried, even when registered (one case per word, upper and lower case)
    $secWords = 'Owner', 'Token', 'Bearer', 'Secret', 'Path', 'Guard', 'Capabilit', 'Process', 'Hardening', 'Docker', 'Broker', 'Peer', 'Grant', 'Quarantine', 'Leak', 'Sandbox', 'Auth', 'Credential', 'Policy', 'Approval', 'Audit', 'Budget', 'Executor', 'Mission', 'Egress', 'Safety', 'Infrastructure', 'Node', 'Endpoint', 'Worktree'
    foreach ($w in $secWords) {
        $cls = "Ryzhuk.Assistant.Tests.Foo.My${w}Tests"
        $fx = New-GateFixture "g11-$w"
        GText $fx "$cls`n"
        GScen $fx 1 1 @("$cls.M"); GScen $fx 2 0 @() 1 -pass @('*')
        GNoRetry "G11 word $w (registered class My${w}Tests)" $fx (GRun $fx)
    }
    $clsLow = 'Ryzhuk.Assistant.Tests.Foo.mytokentests'
    $fx = New-GateFixture 'g11-lower'
    GText $fx "$clsLow`n"
    GScen $fx 1 1 @("$clsLow.M"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G11 word in lower case (mytokentests)' $fx (GRun $fx)
    $fx = New-GateFixture 'g11-method'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("$gCls.Rejects_bad_Token"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G11 word only in the method name (Rejects_bad_Token)' $fx (GRun $fx)

    # --- G12: only an exact class or class.method entry covers a test; a namespace prefix is refused
    $gOther = 'Ryzhuk.Assistant.Tests.Foo.OtherTests.Passing'
    $fx = New-GateFixture 'g12'
    GText $fx "Ryzhuk.Assistant.Tests.Foo`n"
    GScen $fx 1 1 @($gM1) -pass @($gOther); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G12 namespace entry that prefixes two classes in the trx: no retry' $fx (GRun $fx)
    $fx = New-GateFixture 'g12b'
    GText $fx "Ryzhuk.Assistant.Tests.Foo`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G12b namespace entry even when only one class is in the trx: no retry (exact class or class.method only)' $fx (GRun $fx)
    $fx = New-GateFixture 'g12c'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1) -pass @($gOther); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx
    Check 'G12c control: the exact class entry still retries when the trx has other classes' ($r.Code -eq 0 -and $r.Text -match 'flaky retried' -and (GCalls $fx).Count -eq 2) "code=$($r.Code) $($r.Text)"

    # --- G13: names come from TestMethod className+name, not testName; the retry trx must show exactly the failed names, all Passed
    $t = "`t"
    $fx = New-GateFixture 'g13a'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("@@Failed$t$gM1(a: 1)$t$gCls${t}Sometimes_fails"); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx; $calls = GCalls $fx
    Check 'G13a theory row (testName has an argument list, TestMethod is plain): retried, filter is className.name' ($r.Code -eq 0 -and $calls.Count -eq 2 -and (GFilterOf $calls[1]) -ceq "FullyQualifiedName=$gM1") "code=$($r.Code) filter=$(if ($calls.Count -gt 1) { GFilterOf $calls[1] }) $($r.Text)"
    $fx = New-GateFixture 'g13b'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("@@Failed$t$gCls.M;calc$t$gCls${t}Sometimes_fails"); GScen $fx 2 0 @() 1 -pass @('*')
    $r = GRun $fx; $calls = GCalls $fx
    Check 'G13b hostile testName with a plain TestMethod: the testName never reaches the command line, retried with className.name' ($r.Code -eq 0 -and $calls.Count -eq 2 -and (GFilterOf $calls[1]) -ceq "FullyQualifiedName=$gM1" -and ($calls[1] -notmatch 'calc')) "code=$($r.Code) call=$(if ($calls.Count -gt 1) { $calls[1] }) $($r.Text)"
    $fx = New-GateFixture 'g13c'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("@@Failed$t$gM1${t}Ryzhuk.Assistant.Tests.Foo.RealBugTests${t}Broken"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G13c registered testName but unregistered TestMethod class: no retry' $fx (GRun $fx)
    $fx = New-GateFixture 'g13d'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("@@Failed$t$gM1$t$gCls${t}M;calc"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G13d hostile TestMethod name: no retry' $fx (GRun $fx)
    $fx = New-GateFixture 'g13e'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @("@@Failed$t$gM1$t$t"); GScen $fx 2 0 @() 1 -pass @('*')
    GNoRetry 'G13e empty TestMethod className and name: no retry' $fx (GRun $fx)
    $okSummary = 'Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:    1, Duration: 1 s - Ryzhuk.Assistant.Tests.dll (net10.0)'
    $retryBad = [ordered]@{
        'outcome-Failed'      = @{ Names = @("@@Failed$t$gM1$t$gCls${t}Sometimes_fails"); Pass = @() }
        'outcome-NotExecuted' = @{ Names = @("@@NotExecuted$t$gM1$t$gCls${t}Sometimes_fails"); Pass = @() }
        'other-test-passed'   = @{ Names = @(); Pass = @("$gCls.Other") }
        'extra-test-passed'   = @{ Names = @(); Pass = @($gM1, "$gCls.Extra") }
        'passed-and-failed'   = @{ Names = @("@@Failed$t$gCls.Third$t$gCls${t}Third"); Pass = @($gM1) } }
    foreach ($k in $retryBad.Keys) {
        $fx = New-GateFixture "g13-retry-$k"
        GText $fx "$gCls`n"
        GScen $fx 1 1 @($gM1)
        GScen $fx 2 0 $retryBad[$k].Names 1 $okSummary -pass $retryBad[$k].Pass
        $r = GRun $fx
        Check "G13 retry trx ($k): exit 1, TEST FAIL, no TEST PASS, two dotnet test calls" ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match 'TEST PASS' }).Count -eq 0 -and (GCalls $fx).Count -eq 2) "code=$($r.Code) calls=$((GCalls $fx).Count) $($r.Text)"
    }
    $fx = New-GateFixture 'g13-retry-notrx'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 $okSummary
    $r = GRun $fx
    Check 'G13 retry that wrote no passed result (exit 0, console says Passed: 1): exit 1, TEST FAIL' ($r.Code -eq 1 -and @($r.Out | Where-Object { $_ -match '^TEST FAIL' }).Count -eq 1 -and @($r.Out | Where-Object { $_ -match 'TEST PASS' }).Count -eq 0) "code=$($r.Code) $($r.Text)"

    # --- G14: trx names are unique per run (GUID suffix, a path with a space and no trailing backslash); a trx of another run is never read
    $trxNames = New-Object System.Collections.Generic.List[string]
    foreach ($k in 'g14 a sp', 'g14 b sp') {
        $fx = New-GateFixture $k
        GText $fx "$gCls`n"
        GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
        $r = GRun $fx
        $calls = GCalls $fx
        $loggers = @($calls | ForEach-Object { $p = $_ -split [char]31; $i = [array]::IndexOf($p, '--logger'); $j = [array]::LastIndexOf($p, '--logger'); if ($i -ge 0) { $p[$j + 1] } })
        $resDirs = @($calls | ForEach-Object { $p = $_ -split [char]31; $i = [array]::IndexOf($p, '--results-directory'); if ($i -ge 0) { $p[$i + 1] } })
        $mainName = if ($loggers.Count -gt 0) { $loggers[0] -replace '^trx;LogFileName=', '' } else { '' }
        $retryName = if ($loggers.Count -gt 1) { $loggers[1] -replace '^trx;LogFileName=', '' } else { '' }
        $trxNames.Add($mainName); $trxNames.Add($retryName)
        Check "G14 ($k) trx names carry a timestamp and a 32-hex GUID; retried, exit 0" ($r.Code -eq 0 -and $mainName -cmatch '^ryzhuk-verify-\d{8}-\d{6}-[0-9a-f]{32}\.trx$' -and $retryName -cmatch '^ryzhuk-verify-retry-\d{8}-\d{6}-[0-9a-f]{32}\.trx$') "code=$($r.Code) main=$mainName retry=$retryName $($r.Text)"
        Check "G14 ($k) results directory has a space and no trailing backslash, one element" ($resDirs.Count -eq 2 -and $resDirs[0] -ceq $fx.Tmp -and $resDirs[1] -ceq $fx.Tmp -and $fx.Tmp -match ' ' -and -not $resDirs[0].EndsWith('\')) "dirs=$($resDirs -join '|') tmp=$($fx.Tmp)"
    }
    Check 'G14 four trx names of two runs are all different' (@($trxNames | Select-Object -Unique).Count -eq 4 -and @($trxNames | Where-Object { $_ -eq '' }).Count -eq 0) ($trxNames -join ' ')
    $fx = New-GateFixture 'g14-foreign'
    GText $fx "$gCls`n"
    GScen $fx 1 1 @($gM1); GScen $fx 2 0 @() 1 -pass @('*')
    $foreign = '<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results><UnitTestResult testId="x1" testName="' + $gM1 + '" outcome="Failed" /></Results><TestDefinitions><UnitTest name="Sometimes_fails" id="x1"><TestMethod className="' + $gCls + '" name="Sometimes_fails" /></UnitTest></TestDefinitions></TestRun>'
    $now = Get-Date
    foreach ($s in -5..45) { Write-Fixture (Join-Path $fx.Tmp ("ryzhuk-verify-{0:yyyyMMdd-HHmmss}.trx" -f $now.AddSeconds($s))) $foreign }
    Write-Fixture (Join-Path $fx.Tmp ("ryzhuk-verify-{0:yyyyMMdd-HHmmss}-{1}.trx" -f $now, ('0' * 32))) $foreign
    $r = GRun $fx @('-Stage', 'fast', '-NoRestore', '-NoLint') @{ STUB_NO_TRX = '1' }
    GNoRetry 'G14 failed run that wrote no trx while a planted trx of the same second exists: the planted file is not read, no retry' $fx $r

    # --- G15 (GATERAM2): stages all/test run the tests as two passes (Category!=Slow, then Category=Slow) when the free RAM read after the
    # build/lock is below -StageBelowMB (default 2500) or unreadable. Fake RAM via RYZHUK_VERIFY_FREERAM_SEQ: 1st value = start wait, 2nd = decision.
    $gLock = 'auto1g15-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $gBase = '(Category!=Eval)&(FullyQualifiedName!~.AuditRed.)'
    $gStaged = 'STAGED tests: free 2000 MB < 2500 MB, passes Category!=Slow then Category=Slow'
    function GStFixture([string]$name) { $f = New-GateFixture $name; [void](G $f.Repo @('init', '-q')); return $f }
    function GSt($fx, [string]$seq, [string[]]$extra = @()) {
        GRun $fx (@('-Stage', 'test', '-NoLint') + $extra) @{ RYZHUK_SELFTEST = '1'; RYZHUK_VERIFY_LOCK_NAME = $gLock; RYZHUK_VERIFY_FREERAM_SEQ = $seq; RYZHUK_VERIFY_RAM_POLL_SECONDS = '0'; RYZHUK_VERIFY_FREERAM_MB = '' }
    }
    function GLast($fx) { $p = Join-Path $fx.Repo '.git/last-gate.json'; if (Test-Path -LiteralPath $p) { return ([IO.File]::ReadAllText($p) | ConvertFrom-Json) } else { return $null } }
    function GLockFree($fx) { -not (Test-Path -LiteralPath (Join-Path $fx.Tmp "ryzhuk-verify-lock-$gLock.txt")) }
    function GLines($r, [string]$re) { @($r.Out | Where-Object { $_ -match $re }).Count }

    $fx = GStFixture 'g15a'
    GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,2000'
    $calls = @(GCalls $fx)
    $lg = GLast $fx
    $trxA = @($calls | ForEach-Object { if ($_ -match 'trx;LogFileName=([^\x1f]+)') { $Matches[1] } })
    Check 'G15a staged-low-ram: exactly two test calls, filters (<today>)&(Category!=Slow) then (<today>)&(Category=Slow), two distinct trx' ($calls.Count -eq 2 -and (GFilterOf $calls[0]) -ceq "($gBase)&(Category!=Slow)" -and (GFilterOf $calls[1]) -ceq "($gBase)&(Category=Slow)" -and $trxA.Count -eq 2 -and $trxA[0] -cne $trxA[1]) "calls=$($calls.Count) f=$(@($calls | ForEach-Object { GFilterOf $_ }) -join ' | ') $($r.Text)"
    Check 'G15a staged-low-ram: exactly one STAGED tests line with free and threshold' ((GLines $r '^STAGED tests:') -eq 1 -and @($r.Out | Where-Object { $_ -ceq $gStaged }).Count -eq 1) $r.Text
    Check 'G15a both-green: exit 0, one TEST PASS, no TEST FAIL, both summary lines' ($r.Code -eq 0 -and (GLines $r '^TEST PASS') -eq 1 -and (GLines $r '^TEST FAIL') -eq 0 -and (GLines $r '^Passed!\s+-\s+Failed:\s+0, Passed:\s+4,') -eq 1 -and (GLines $r '^Passed!\s+-\s+Failed:\s+0, Passed:\s+3,') -eq 1) "code=$($r.Code) $($r.Text)"
    Check 'G15a both-green: last-gate.json pass with summed counts (7 passed, 0 failed); lock holder file removed' ($lg -and $lg.result -ceq 'pass' -and $lg.passed -eq 7 -and $lg.failed -eq 0 -and (GLockFree $fx)) "lg=$($lg | ConvertTo-Json -Compress)"

    foreach ($seq in '3500,2500', '3000') {
        $fx = GStFixture "g15b-$($seq -replace ',', '-')"
        GScen $fx 1 0 @() 4
        $r = GSt $fx $seq
        $calls = @(GCalls $fx)
        Check "G15b enough-ram ($seq): exit 0, one test call with today's filter, no STAGED line" ($r.Code -eq 0 -and $calls.Count -eq 1 -and (GFilterOf $calls[0]) -ceq $gBase -and (GLines $r '^STAGED') -eq 0 -and (GLines $r '^TEST PASS') -eq 1) "code=$($r.Code) calls=$($calls.Count) $($r.Text)"
    }

    $fx = GStFixture 'g15c'
    GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,error'
    $calls = @(GCalls $fx)
    Check 'G15c ram-unreadable at the decision: staged (fail safe), `free unreadable` in the STAGED line, two calls, exit 0' ($r.Code -eq 0 -and $calls.Count -eq 2 -and (GFilterOf $calls[1]) -ceq "($gBase)&(Category=Slow)" -and @($r.Out | Where-Object { $_ -ceq 'STAGED tests: free unreadable, passes Category!=Slow then Category=Slow' }).Count -eq 1) "code=$($r.Code) calls=$($calls.Count) $($r.Text)"

    $fx = GStFixture 'g15d'
    GScen $fx 1 1 @('Ryzhuk.Assistant.Tests.Foo.RealBugTests.Broken'); GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,2000'
    $lg = GLast $fx
    Check 'G15d first-pass-fails: second pass not started (one call, reported not run), one TEST FAIL, exit 1, last-gate fail, lock file removed' ($r.Code -eq 1 -and (GCalls $fx).Count -eq 1 -and (GLines $r '^TEST FAIL') -eq 1 -and (GLines $r '^TEST PASS') -eq 0 -and $r.Text -match 'Category=Slow not run' -and $lg -and $lg.result -ceq 'fail' -and (GLockFree $fx)) "code=$($r.Code) calls=$((GCalls $fx).Count) lg=$($lg | ConvertTo-Json -Compress) $($r.Text)"
    $fx = GStFixture 'g15e'
    GScen $fx 1 0 @() 4; GScen $fx 2 1 @('Ryzhuk.Assistant.Tests.Foo.RealBugTests.Broken')
    $r = GSt $fx '3500,2000'
    $lg = GLast $fx
    Check 'G15e second-pass-fails: two calls, one TEST FAIL, exit 1, last-gate fail with summed counts 4+9 passed and 0+1 failed' ($r.Code -eq 1 -and (GCalls $fx).Count -eq 2 -and (GLines $r '^TEST FAIL') -eq 1 -and (GLines $r '^TEST PASS') -eq 0 -and $lg -and $lg.result -ceq 'fail' -and $lg.passed -eq 13 -and $lg.failed -eq 1 -and (GLockFree $fx)) "code=$($r.Code) lg=$($lg | ConvertTo-Json -Compress) $($r.Text)"
    $fx = GStFixture 'g15g'
    GScen $fx 1 0 @() 9 ''; GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,2000'
    Check 'G15g pass-summary-unreadable (exit 0, no summary line): TEST FAIL, exit 1, second pass not run' ($r.Code -eq 1 -and (GCalls $fx).Count -eq 1 -and (GLines $r '^TEST FAIL') -eq 1 -and (GLines $r '^TEST PASS') -eq 0) "code=$($r.Code) calls=$((GCalls $fx).Count) $($r.Text)"

    $fx = GStFixture 'g15f'
    GText $fx "$gCls`n"
    GScen $fx 1 0 @() 4; GScen $fx 2 1 @($gM1); GScen $fx 3 0 @() 1 -pass @('*')
    $r = GSt $fx '3500,2000' @('-Filter', 'FullyQualifiedName~Foo')
    $calls = @(GCalls $fx)
    $uf = '((FullyQualifiedName~Foo)&(Category!=Eval))&(FullyQualifiedName!~.AuditRed.)'
    Check 'G15f user-filter: each pass filter = (X AND exclusions) AND its category term' ($calls.Count -ge 2 -and (GFilterOf $calls[0]) -ceq "($uf)&(Category!=Slow)" -and (GFilterOf $calls[1]) -ceq "($uf)&(Category=Slow)") "f=$(@($calls | ForEach-Object { GFilterOf $_ }) -join ' | ')"
    Check 'G15f flaky in pass 2: retried once inside pass 2 (third call = FullyQualifiedName=<name>), one TEST PASS (flaky retried), exit 0' ($r.Code -eq 0 -and $calls.Count -eq 3 -and (GFilterOf $calls[2]) -ceq "FullyQualifiedName=$gM1" -and (GLines $r '^TEST PASS') -eq 1 -and $r.Text -match [regex]::Escape("flaky retried: $gM1")) "code=$($r.Code) calls=$($calls.Count) $($r.Text)"

    $fx = GStFixture 'g15h'
    GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,2000' @('-StageBelowMB', '0')
    Check 'G15h -StageBelowMB 0 never stages: one call, today filter, no STAGED, exit 0' ($r.Code -eq 0 -and (GCalls $fx).Count -eq 1 -and (GFilterOf @(GCalls $fx)[0]) -ceq $gBase -and (GLines $r '^STAGED') -eq 0) "code=$($r.Code) $($r.Text)"
    foreach ($bad in '-1', '1048577', 'abc') {
        $fx = GStFixture "g15h-bad$bad"
        GScen $fx 1 0 @() 4
        $r = GSt $fx '3500,2000' @('-StageBelowMB', $bad)
        Check "G15h -StageBelowMB '$bad' outside the range: refused, non-zero exit, no dotnet call at all, no lock file" ($r.Code -ne 0 -and -not (Test-Path -LiteralPath (Join-Path $fx.Stub 'calls.log')) -and (GLockFree $fx)) "code=$($r.Code) $($r.Text)"
    }

    $fx = GStFixture 'g15i'
    GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 3
    $r = GRun $fx @('-Stage', 'all', '-NoRestore', '-NoLint', '-Filter', 'FullyQualifiedName~Foo') @{ RYZHUK_SELFTEST = '1'; RYZHUK_VERIFY_LOCK_NAME = $gLock; RYZHUK_VERIFY_FREERAM_SEQ = '3500,2000'; RYZHUK_VERIFY_FREERAM_MB = '' }
    Check 'G15i stage all: one build, then two staged test calls, exit 0' ($r.Code -eq 0 -and (GCalls $fx 'build').Count -eq 1 -and (GCalls $fx).Count -eq 2 -and (GLines $r '^STAGED tests:') -eq 1) "code=$($r.Code) $($r.Text)"

    # --- G16 (GATERAM2FIX1): a staged pass whose filter selects nothing (exit 0, no summary, the VSTest no-match line) is EMPTY: green 0/0
    # with -Filter, never alone, never in a full gate; exit 0 with neither line stays `summary unreadable` (G15g).
    $gNoMatch = 'No test matches the given testcase filter `(X)&(Category=Slow)` in C:\t\Ryzhuk.Assistant.Tests.dll'
    $gF = @('-Filter', 'FullyQualifiedName~Foo')
    $fx = GStFixture 'g16a'
    GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 0 $gNoMatch
    $r = GSt $fx '3500,2000' $gF; $lg = GLast $fx
    Check 'G16a empty-pass-2 green: two calls, exit 0, one TEST PASS, last-gate pass with pass-1 counts only (4/0)' ($r.Code -eq 0 -and (GCalls $fx).Count -eq 2 -and (GLines $r '^TEST PASS') -eq 1 -and (GLines $r '^TEST FAIL') -eq 0 -and $lg -and $lg.result -ceq 'pass' -and $lg.passed -eq 4 -and $lg.failed -eq 0) "code=$($r.Code) lg=$($lg | ConvertTo-Json -Compress) $($r.Text)"
    $fx = GStFixture 'g16b'
    GScen $fx 1 0 @() 0 $gNoMatch; GScen $fx 2 0 @() 3
    $r = GSt $fx '3500,2000' $gF; $lg = GLast $fx
    Check 'G16b empty-pass-1 runs pass 2: two calls, exit 0, one TEST PASS, last-gate pass with pass-2 counts (3/0)' ($r.Code -eq 0 -and (GCalls $fx).Count -eq 2 -and (GLines $r '^TEST PASS') -eq 1 -and $lg -and $lg.result -ceq 'pass' -and $lg.passed -eq 3 -and $lg.failed -eq 0) "code=$($r.Code) lg=$($lg | ConvertTo-Json -Compress) $($r.Text)"
    $fx = GStFixture 'g16c'
    GScen $fx 1 0 @() 0 $gNoMatch; GScen $fx 2 0 @() 0 $gNoMatch
    $r = GSt $fx '3500,2000' $gF; $lg = GLast $fx
    Check 'G16c both-empty fails: exit 1, one TEST FAIL with `no test selected`, no TEST PASS, last-gate fail' ($r.Code -eq 1 -and (GLines $r '^TEST FAIL.*no test selected') -eq 1 -and (GLines $r '^TEST PASS') -eq 0 -and $lg -and $lg.result -ceq 'fail') "code=$($r.Code) lg=$($lg | ConvertTo-Json -Compress) $($r.Text)"
    foreach ($k in 'pass2', 'pass1') {
        $fx = GStFixture "g16d-$k"
        if ($k -eq 'pass2') { GScen $fx 1 0 @() 4; GScen $fx 2 0 @() 0 $gNoMatch } else { GScen $fx 1 0 @() 0 $gNoMatch; GScen $fx 2 0 @() 3 }
        $r = GSt $fx '3500,2000'; $lg = GLast $fx
        Check "G16d full-gate empty-pass fails ($k empty, no -Filter): exit 1, one TEST FAIL, no TEST PASS, last-gate fail" ($r.Code -eq 1 -and (GLines $r '^TEST FAIL') -eq 1 -and (GLines $r '^TEST PASS') -eq 0 -and $lg -and $lg.result -ceq 'fail') "code=$($r.Code) $($r.Text)"
    }
    foreach ($k in 'pass1', 'pass2') {
        $fx = GStFixture "g16e-$k"
        if ($k -eq 'pass1') { GScen $fx 1 1 @() 0 $gNoMatch; GScen $fx 2 0 @() 3 } else { GScen $fx 1 0 @() 4; GScen $fx 2 1 @() 0 $gNoMatch }
        $r = GSt $fx '3500,2000' $gF
        Check "G16e no-match-with-nonzero-exit fails ($k): exit 1, one TEST FAIL, no TEST PASS" ($r.Code -eq 1 -and (GLines $r '^TEST FAIL') -eq 1 -and (GLines $r '^TEST PASS') -eq 0) "code=$($r.Code) $($r.Text)"
    }
    $odd = [ordered]@{ 'G15g-with-filter no line at all' = @(@(), ''); 'indented' = @(@(), "  $gNoMatch"); 'prefixed' = @(@(), "Note: $gNoMatch"); 'no-filter-part' = @(@(), 'No test matches the given testcase filter')
        'in-test-name' = @(@('Foo.No test matches the given testcase filter `x` in y'), '') }
    foreach ($k in $odd.Keys) {
        $fx = GStFixture "g16f-$k"
        GScen $fx 1 0 $odd[$k][0] 0 $odd[$k][1]; GScen $fx 2 0 @() 3
        $r = GSt $fx '3500,2000' $gF
        Check "G16f odd no-match text ($k) is not EMPTY: exit 1, TEST FAIL summary unreadable, pass 2 not run" ($r.Code -eq 1 -and (GCalls $fx).Count -eq 1 -and (GLines $r '^TEST FAIL.*summary unreadable') -eq 1 -and (GLines $r '^TEST PASS') -eq 0) "code=$($r.Code) calls=$((GCalls $fx).Count) $($r.Text)"
    }
    }   # end of $runG

    if ($runD -or $runE) {
    function FileSha([string]$p) { if (Test-Path -LiteralPath $p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash } else { '<none>' } }
    $realRoadmap = Join-Path $repoRoot 'docs/ROADMAP.json'
    $realNext = Join-Path $repoRoot 'NEXT.md'
    $realStatusMd = Join-Path $repoRoot 'docs/PROJECT_STATUS.md'
    $realHandoffs = Join-Path $env:USERPROFILE '.claude/tools/sessions/handoffs'
    $realDocsBefore = (FileSha $realRoadmap) + (FileSha $realNext) + (FileSha $realStatusMd)
    $realHandoffsBefore = if (Test-Path -LiteralPath $realHandoffs) { (@(Get-ChildItem -LiteralPath $realHandoffs -Force | ForEach-Object { "$($_.Name):$($_.Length):$($_.LastWriteTimeUtc.Ticks)" }) -join '|') } else { '<none>' }
    $realGitStateBefore = ((G $repoRoot @('branch', '--list')).Out -join '|') + ((G $repoRoot @('status', '--porcelain')).Out -join '|')
    $e9d = [string][char]0xE9; $u9d = [string][char]0xFC
    }

    if ($runD) {
    # ================================================================================================================
    # Section D: review-pack.ps1 (throwaway git repo with a task branch, a security branch and a 2 MB branch)
    # ================================================================================================================
    $reviewPack = Join-Path $scripts 'review-pack.ps1'
    $dRoot = Join-Path $tmp 'dpack'
    New-Item -ItemType Directory -Force -Path $dRoot | Out-Null
    $dRepo = Join-Path $dRoot ('p' + $e9d + 'ck-' + $u9d + ' repo')   # non-ASCII path with a space
    $dOut = Join-Path $dRoot ('out ' + $e9d)
    New-Item -ItemType Directory -Force -Path $dRepo, (Join-Path $dRepo 'docs/process'), (Join-Path $dRepo 'src') | Out-Null
    [void](G $dRepo @('init', '-q', '-b', 'main'))
    [void](G $dRepo @('config', 'user.name', 'selftest'))
    [void](G $dRepo @('config', 'user.email', 'selftest@example.invalid'))
    [void](G $dRepo @('config', 'core.autocrlf', 'false'))
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/process/SECURITY-PATHS.txt') -Destination (Join-Path $dRepo 'docs/process/SECURITY-PATHS.txt')
    Write-Fixture (Join-Path $dRepo 'src/a.txt') "base`n"
    [void](G $dRepo @('add', '-A'))
    [void](G $dRepo @('commit', '-q', '-m', 'base'))

    # DP1: normal change set incl. paths that must be excluded (bin/obj/lock/binary) and a non-ASCII file name
    [void](G $dRepo @('checkout', '-q', '-b', 'task/DP1-demo'))
    New-Item -ItemType Directory -Force -Path (Join-Path $dRepo 'scripts'), (Join-Path $dRepo 'docs'), (Join-Path $dRepo 'bin/Debug'), (Join-Path $dRepo 'obj') | Out-Null
    Write-Fixture (Join-Path $dRepo 'scripts/foo.ps1') "Write-Output 'hello-pack-marker'`n"
    Write-Fixture (Join-Path $dRepo 'docs/note.md') "a note`n"
    Write-Fixture (Join-Path $dRepo 'bin/Debug/junk.dll') "BINJUNK-MARKER`n"
    Write-Fixture (Join-Path $dRepo 'obj/gen.txt') "OBJJUNK-MARKER`n"
    Write-Fixture (Join-Path $dRepo 'thing.lock') "LOCKJUNK-MARKER`n"
    [IO.File]::WriteAllBytes((Join-Path $dRepo 'img.bin'), [byte[]](0x89, 0x50, 0x00, 0x00, 0x41, 0x42, 0x00, 0x01))
    Write-Fixture (Join-Path $dRepo ('caf' + $e9d + '.txt')) ("caf" + $e9d + " " + $u9d + "nicode-marker`n")
    Write-Fixture (Join-Path $dRepo 'secret.txt') "key = ghp_abcdefghijklmnopqrstuvwxyz0123456789ABCD`ntoken: planted-secret-value-123`n{`"OwnerToken`": `"json-secret-AAA111`", `"name`": `"visible-name`"}`nGITHUB_TOKEN=envsecret-BBB222`n`$env:X_TOKEN = 'psquoted CCC333'`nexport MY_API_KEY=`"quoted key DDD444`"`n{`"client_secret`":`"eee555`",`"Password`" : `"fff666`"}`n"
    [void](G $dRepo @('add', '-A', '-f'))
    [void](G $dRepo @('commit', '-q', '-m', 'dp1 change'))
    [void](G $dRepo @('checkout', '-q', 'main'))
    # DP2: a 2 MB text file
    [void](G $dRepo @('checkout', '-q', '-b', 'task/DP2-big'))
    $sb = New-Object Text.StringBuilder
    for ($i = 0; $i -lt 40000; $i++) { [void]$sb.Append("line $i the quick brown fox jumps over the lazy dog 0123456789`n") }
    Write-Fixture (Join-Path $dRepo 'big.txt') $sb.ToString()
    [void](G $dRepo @('add', '-A'))
    [void](G $dRepo @('commit', '-q', '-m', 'dp2 big'))
    [void](G $dRepo @('checkout', '-q', 'main'))
    # DP3: touches a security directory
    [void](G $dRepo @('checkout', '-q', '-b', 'task/DP3-sec'))
    New-Item -ItemType Directory -Force -Path (Join-Path $dRepo 'src/Security') | Out-Null
    Write-Fixture (Join-Path $dRepo 'src/Security/Gate.cs') "class Gate { }`n"
    [void](G $dRepo @('add', '-A'))
    [void](G $dRepo @('commit', '-q', '-m', 'dp3 sec'))
    [void](G $dRepo @('checkout', '-q', 'main'))

    $briefText = "Task DP1: demo`nWorktree: x`nAcceptance (cases):`n1. ACCEPT-MARKER-ONE should be copied`n2. second ACCEPT-MARKER-TWO line`nRecurring findings (tick each): SHOULD-NOT-BE-COPIED`nOut of scope: OUTSCOPE-MARKER src/ only`nReport: SHOULD-NOT-BE-COPIED-EITHER`n"
    $briefPath = Join-Path $dRoot 'brief.md'
    Write-Fixture $briefPath $briefText
    $packFile = Join-Path $dOut 'review-DP1.md'

    # --- pack-ok
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Brief', $briefPath, '-Repo', $dRepo, '-Out', $dOut)
    Check 'pack-ok: exit 0, ONE stdout line with path and size' ($r.Code -eq 0 -and $r.Out.Count -eq 1 -and $r.Out[0] -like "*review-DP1.md*") "code=$($r.Code) $($r.Text)"
    $pt = if (Test-Path -LiteralPath $packFile) { [IO.File]::ReadAllText($packFile, $utf8) } else { '' }
    Check 'pack-ok: diff stat header, stat lines and diff body present' ($pt -match 'git diff --stat main\.\.task/DP1-demo' -and $pt -match 'foo\.ps1\s+\|' -and $pt -match 'hello-pack-marker') "len=$($pt.Length)"
    Check 'pack-ok: brief Acceptance and Out of scope extracted, other sections not copied' ($pt -match 'ACCEPT-MARKER-ONE' -and $pt -match 'ACCEPT-MARKER-TWO' -and $pt -match 'OUTSCOPE-MARKER' -and $pt -notmatch 'SHOULD-NOT-BE-COPIED')
    Check 'pack-ok: pick-reviewer recommendation present (revisore-codice for a scripts+docs diff)' ($pt -match '(?m)^Recommended reviewer: revisore-codice')
    Check 'pack-excluded: bin/obj/lock/binary paths and contents absent' ($pt -notmatch 'junk\.dll|BINJUNK|gen\.txt|OBJJUNK|thing\.lock|LOCKJUNK|img\.bin')
    Check 'pack-nonascii: non-ASCII file name and content preserved' ($pt.Contains('caf' + $e9d + '.txt') -and $pt.Contains($u9d + 'nicode-marker'))
    Check 'pack-secret: planted token redacted in the pack' ($pt -notmatch 'ghp_abcdefghijklmnopqrstuvwxyz' -and $pt -notmatch 'planted-secret-value-123' -and $pt -match '\[REDACTED\]')
    Check 'pack-secret-forms: JSON keys (OwnerToken, client_secret, Password), GITHUB_TOKEN=, $env:X_TOKEN = quoted and MY_API_KEY="..." are redacted, harmless fields kept' ($pt -notmatch 'json-secret-AAA111|envsecret-BBB222|CCC333|DDD444|eee555|fff666' -and $pt.Contains('visible-name')) (([regex]::Matches($pt, '(?m)^.*(AAA111|BBB222|CCC333|DDD444|eee555|fff666).*$') | ForEach-Object { $_.Value }) -join ' / ')
    # --- pack-rerun: same inputs overwrite the same single file
    $h1 = FileSha $packFile
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Brief', $briefPath, '-Repo', $dRepo, '-Out', $dOut)
    Check 'pack-rerun: exit 0, same single file, identical content' ($r.Code -eq 0 -and (FileSha $packFile) -eq $h1 -and @(Get-ChildItem -LiteralPath $dOut -Force).Count -eq 1) "code=$($r.Code) $($r.Text)"
    # --- pack-sec
    $r = Run $reviewPack @('-Id', 'DP3', '-Branch', 'task/DP3-sec', '-Repo', $dRepo, '-Out', $dOut)
    $st = if (Test-Path -LiteralPath (Join-Path $dOut 'review-DP3.md')) { [IO.File]::ReadAllText((Join-Path $dOut 'review-DP3.md'), $utf8) } else { '' }
    Check 'pack-sec: security path -> revisore-sicurezza recommended; no -Brief noted' ($r.Code -eq 0 -and $st -match '(?m)^Recommended reviewer: revisore-sicurezza' -and $st -match 'no -Brief given') "code=$($r.Code) $($r.Text)"
    # --- pack-truncate: 2 MB diff cut at the 400 KB default
    $r = Run $reviewPack @('-Id', 'DP2', '-Branch', 'task/DP2-big', '-Repo', $dRepo, '-Out', $dOut)
    $bigFile = Join-Path $dOut 'review-DP2.md'
    $bt = if (Test-Path -LiteralPath $bigFile) { [IO.File]::ReadAllText($bigFile, $utf8) } else { '' }
    $bigSize = if (Test-Path -LiteralPath $bigFile) { (Get-Item -LiteralPath $bigFile).Length } else { 0 }
    Check 'pack-truncate: exit 0, TRUNCATED line with remaining KB, file <= 400 KB + header slack' ($r.Code -eq 0 -and $bt -match '(?m)^TRUNCATED: (\d+) more KB, read the files' -and $bigSize -gt 300000 -and $bigSize -lt (400 * 1024 + 8192)) "code=$($r.Code) size=$bigSize $($r.Text)"
    $m = [regex]::Match($bt, '(?m)^TRUNCATED: (\d+) more KB')
    Check 'pack-truncate: remaining KB matches the diff size minus 400 KB' ($m.Success -and [int]$m.Groups[1].Value -gt 1700 -and [int]$m.Groups[1].Value -lt 2600) "n=$($m.Groups[1].Value)"
    $r = Run $reviewPack @('-Id', 'DP2', '-Branch', 'task/DP2-big', '-Repo', $dRepo, '-Out', $dOut, '-MaxKB', '1')
    $bt = [IO.File]::ReadAllText($bigFile, $utf8)
    Check 'pack-truncate-maxkb: -MaxKB 1 cuts the diff at 1 KB' ($r.Code -eq 0 -and $bt -match '(?m)^TRUNCATED: \d+ more KB' -and (Get-Item -LiteralPath $bigFile).Length -lt 6000) "code=$($r.Code) size=$((Get-Item -LiteralPath $bigFile).Length)"
    $r = Run $reviewPack @('-Id', 'DP2', '-Branch', 'task/DP2-big', '-Repo', $dRepo, '-Out', $dOut, '-MaxKB', '0')
    Check 'pack-hostile-maxkb: -MaxKB 0 and 99999999 exit 2' ($r.Code -eq 2 -and (Run $reviewPack @('-Id', 'DP2', '-Branch', 'task/DP2-big', '-Repo', $dRepo, '-Out', $dOut, '-MaxKB', '99999999')).Code -eq 2) "code=$($r.Code)"
    # --- hostile ids / branches / briefs: nothing is written
    $hostOut = Join-Path $dRoot 'hostile-out'
    foreach ($bad in @('a;b', '..', 'a b', "x$e9d", 'a/b', ('z' * 60), 'a..b')) {
        $r = Run $reviewPack @('-Id', $bad, '-Branch', 'task/DP1-demo', '-Repo', $dRepo, '-Out', $hostOut)
        Check "pack-hostile-id: '$bad' exit 2, nothing written" ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    }
    foreach ($bad in @('x;y', 'a..b', 'refs/heads/..', 'task/DP1-demo.lock', 'task\DP1-demo', "task/$e9d")) {
        $r = Run $reviewPack @('-Id', 'DP1', '-Branch', $bad, '-Repo', $dRepo, '-Out', $hostOut)
        Check "pack-hostile-branch: '$bad' exit 2, nothing written" ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    }
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch:-x', '-Repo', $dRepo, '-Out', $hostOut)
    Check "pack-hostile-branch: '-x' (option-like) exit 2, nothing written" ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/NOPE-missing', '-Repo', $dRepo, '-Out', $hostOut)
    Check 'pack-missing-branch: exit 4, nothing written' ($r.Code -eq 4 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $r = Run $reviewPack @('-Id', 'NOPE9', '-Repo', $dRepo, '-Out', $hostOut)
    Check 'pack-missing-default-branch: no task/<id>-* branch -> exit 4' ($r.Code -eq 4 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Repo', (Join-Path $dRoot 'no-such-repo'), '-Out', $hostOut)
    Check 'pack-not-a-repo: exit 2 or 4, nothing written' ($r.Code -in 2, 4 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Repo', $dRepo, '-Brief', (Join-Path $dRoot 'no-brief.md'), '-Out', $hostOut)
    Check 'pack-hostile-brief: missing brief exit 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $bigBrief = Join-Path $dRoot 'big-brief.md'
    [IO.File]::WriteAllText($bigBrief, ('Acceptance: ' + ('x' * 2200000)), $utf8)
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Repo', $dRepo, '-Brief', $bigBrief, '-Out', $hostOut)
    Check 'pack-hostile-brief: 2 MB brief exit 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $hostOut)) "code=$($r.Code) $($r.Text)"
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Repo', $dRepo, '-Out', $briefPath)
    Check 'pack-hostile-out: -Out is an existing file -> exit 2, file untouched' ($r.Code -eq 2 -and [IO.File]::ReadAllText($briefPath, $utf8) -eq $briefText) "code=$($r.Code) $($r.Text)"
    # --- odd brief bytes: BOM + CRLF + NUL + control chars + a very long line
    $oddBrief = Join-Path $dRoot 'odd-brief.md'
    $oddText = "Task DP1: demo`r`nAcceptance (cases):`r`n1. ODD-ACCEPT$([char]0)MARKER`r`n2. " + ('long ' * 20000) + "`r`nOut of scope: ODD-OUT$([char]7)MARKER`r`nReport: stop`r`n"
    [IO.File]::WriteAllText($oddBrief, $oddText, (New-Object System.Text.UTF8Encoding($true)))
    $r = Run $reviewPack @('-Id', 'DP1', '-Branch', 'task/DP1-demo', '-Repo', $dRepo, '-Brief', $oddBrief, '-Out', $dOut)
    $ot = [IO.File]::ReadAllText($packFile, $utf8)
    Check 'pack-odd-brief: BOM/CRLF/NUL/control chars/long line: exit 0, markers present without NUL, no raw CR, long line capped' ($r.Code -eq 0 -and $ot -match 'ODD-ACCEPTMARKER' -and $ot -match 'ODD-OUTMARKER' -and $ot.IndexOf([char]0) -lt 0 -and $ot.IndexOf([char]7) -lt 0 -and $ot.IndexOf("`r") -lt 0 -and $ot.Length -lt 250000) "code=$($r.Code) len=$($ot.Length) a=$($ot -match 'ODD-ACCEPTMARKER') o=$($ot -match 'ODD-OUTMARKER') nul=$($ot.IndexOf([char]0)) bel=$($ot.IndexOf([char]7)) cr=$($ot.IndexOf("`r"))"
    # --- pack-default: no optional argument; the real repo (read-only) and a fake USERPROFILE, so the default Out is under the fake home
    $realBranch = @((G $repoRoot @('for-each-ref', '--format=%(refname:short)', 'refs/heads/task/AUTO1-*')).Out | Where-Object { $_ })
    $r = Run $reviewPack @('-Id', 'AUTO1')
    $defFile = Join-Path $fakeHome '.claude/tools/sessions/briefs/AUTO1/review-AUTO1.md'
    if ($realBranch.Count -eq 1) {
        Check 'pack-default: -Id only -> exit 0, file in the default briefs dir (fake home), <= 10 lines, <= 400 KB + slack' ($r.Code -eq 0 -and $r.Out.Count -le 10 -and (Test-Path -LiteralPath $defFile) -and (Get-Item -LiteralPath $defFile).Length -lt (400 * 1024 + 16384)) "code=$($r.Code) $($r.Text)"
    }
    else {
        Check 'pack-default: no task/AUTO1-* branch in this repo -> exit 4 and nothing written' ($r.Code -eq 4 -and -not (Test-Path -LiteralPath $defFile)) "code=$($r.Code) $($r.Text)"
    }
    }   # end of $runD

    if ($runE) {
    # ================================================================================================================
    # Section E: docs-sync.ps1 (throwaway repo with a stub status.ps1; real roadmap only COPIED for sync-default)
    # ================================================================================================================
    $docsSync = Join-Path $scripts 'docs-sync.ps1'
    $eRoot = Join-Path $tmp 'esync'
    New-Item -ItemType Directory -Force -Path $eRoot | Out-Null
    $mid = [string][char]0xB7; $lq = [string][char]0xAB; $rq = [string][char]0xBB
    $roadLF = @(
        '{',
        '  "version": 1,',
        '  "updated_at": "2026-10-15T12:30:00+02:00",',
        '  "project": "Ryzhuk Assistant",',
        '  "phases": [',
        '    {',
        '      "id": "fase-x",',
        "      `"title`": `"Fase X $mid Citt$e9d`",",
        '      "status": "in_progress",',
        '      "tasks": [',
        '        {',
        '          "id": "TASK-001",',
        "          `"title`": `"Prima ${lq}cosa${rq}`",",
        '          "status": "in_progress",',
        '          "summary": "mentions \"id\": \"TASK-002\" and \"status\": \"todo\" inside a string",',
        '          "steps": [ { "title": "s1", "status": "todo", "note": "n" } ],',
        '          "work": []',
        '        },',
        "        { `"id`": `"TASK-002`", `"title`": `"Seconda citt$e9d`", `"status`": `"todo`", `"summary`": `"inline`" },",
        '        { "id": "TASK-003", "title": "Terza", "status": "todo", "completed_on": "2026-01-01", "summary": "has date" },',
        '        { "id": "TASK-004", "title": "Quarta", "status": "todo" },',
        '        { "id": "TASK-DUP", "title": "Dup one", "status": "todo" },',
        '        { "id": "TASK-DUP", "title": "Dup two", "status": "todo" },',
        '        { "id": "Fase 0", "title": "With space", "status": "todo" }',
        '      ]',
        '    }',
        '  ]',
        '}',
        ''
    ) -join "`n"
    $statusStub = @(
        'param([switch]$Check)',
        '$root = Split-Path -Parent $PSScriptRoot',
        'Add-Content -LiteralPath (Join-Path $root ''status.ran'') -Value ''ran''',
        'if ($env:SYNC_STUB_MODE -eq ''fail'') { Write-Output ''STATUS BOOM''; exit 1 }',
        'Write-Output ''STATUS UPDATED: stub''',
        'exit 0'
    ) -join "`n"
    function New-SyncFixture([string]$name, [string]$text = $roadLF, [Text.Encoding]$enc = $null, [switch]$CopyScript) {
        if (-not $enc) { $enc = $utf8 }
        $d = Join-Path $eRoot ($name + ' ' + $e9d)
        New-Item -ItemType Directory -Force -Path (Join-Path $d 'docs'), (Join-Path $d 'scripts') | Out-Null
        [IO.File]::WriteAllText((Join-Path $d 'docs/ROADMAP.json'), $text, $enc)
        [IO.File]::WriteAllText((Join-Path $d 'scripts/status.ps1'), $statusStub, $utf8)
        if ($CopyScript) { Copy-Item -LiteralPath $docsSync -Destination (Join-Path $d 'scripts/docs-sync.ps1') }
        [pscustomobject]@{ Dir = $d; Road = (Join-Path $d 'docs/ROADMAP.json'); Ran = (Join-Path $d 'status.ran') }
    }
    function Sync($fx, [string]$id, [string]$outcome, [string]$hash, [string[]]$more = @(), [hashtable]$extraEnv = @{}) {
        Run $docsSync (@('-Id', $id, '-Outcome', $outcome, '-Merge', $hash, '-Repo', $fx.Dir, '-Now', '2026-10-18T10:00:00+02:00') + $more) $extraEnv
    }
    function RanCount($fx) { if (Test-Path -LiteralPath $fx.Ran) { @(Get-Content -LiteralPath $fx.Ran).Count } else { 0 } }
    function Bytes-Of([string]$text, [bool]$bom) { $b = $utf8.GetBytes($text); if ($bom) { [byte[]](0xEF, 0xBB, 0xBF) + $b } else { $b } }
    function Same-Bytes([byte[]]$a, [byte[]]$b) { [Convert]::ToBase64String($a) -eq [Convert]::ToBase64String($b) }
    $nl = "`n"
    $newUpd = '  "updated_at": "2026-10-18T10:00:00+02:00",'
    $oldUpd = '  "updated_at": "2026-10-15T12:30:00+02:00",'

    # --- sync-done-multiline: only the intended lines differ (expected text built independently)
    $fx = New-SyncFixture 'multi'
    $orig = [IO.File]::ReadAllBytes($fx.Road)
    $r = Sync $fx 'TASK-001' 'done' 'ABC1234'
    $expected = $roadLF.Replace($oldUpd, $newUpd).Replace(('          "title": "Prima ' + $lq + 'cosa' + $rq + '",' + $nl + '          "status": "in_progress",'), ('          "title": "Prima ' + $lq + 'cosa' + $rq + '",' + $nl + '          "status": "done",' + $nl + '          "merge": "abc1234",' + $nl + '          "completed_on": "2026-10-18",'))
    Check 'sync-done-multiline: exit 0, output <= 10 lines, bytes equal the expected text (only updated_at, status, +merge, +completed_on differ)' ($r.Code -eq 0 -and $r.Out.Count -le 10 -and (Same-Bytes ([IO.File]::ReadAllBytes($fx.Road)) (Bytes-Of $expected $false))) "code=$($r.Code) $($r.Text)"
    Check 'sync-status-follows: status.ps1 ran once after the edit' ((RanCount $fx) -eq 1) "ran=$(RanCount $fx)"
    # --- sync-idempotent
    $h = FileSha $fx.Road
    $r = Sync $fx 'TASK-001' 'done' 'abc1234'
    Check 'sync-idempotent: second identical run prints NO CHANGE, file identical, status.ps1 not re-run' ($r.Code -eq 0 -and $r.Text -match 'NO CHANGE' -and (FileSha $fx.Road) -eq $h -and (RanCount $fx) -eq 1) "code=$($r.Code) $($r.Text)"
    # --- sync-new-hash: merge replaced, completed_on kept
    $r = Sync $fx 'TASK-001' 'done' 'ffff9999'
    $expected2 = $expected.Replace('"merge": "abc1234"', '"merge": "ffff9999"')
    Check 'sync-new-hash: merge value replaced in place, completed_on unchanged, no duplicate key' ($r.Code -eq 0 -and (Same-Bytes ([IO.File]::ReadAllBytes($fx.Road)) (Bytes-Of $expected2 $false))) "code=$($r.Code) $($r.Text)"
    # --- sync-done-inline and sync-partial (status last in the object) on the same file
    $fx = New-SyncFixture 'inline'
    $r1 = Sync $fx 'TASK-002' 'done' 'abc1234'
    $r2 = Sync $fx 'TASK-004' 'partial' 'abc1234'
    $expected = $roadLF.Replace($oldUpd, $newUpd)
    $expected = $expected.Replace('"status": "todo", "summary": "inline" }', '"status": "done", "merge": "abc1234", "completed_on": "2026-10-18", "summary": "inline" }')
    $expected = $expected.Replace('{ "id": "TASK-004", "title": "Quarta", "status": "todo" }', '{ "id": "TASK-004", "title": "Quarta", "status": "partial", "merge": "abc1234" }')
    Check 'sync-done-inline + sync-partial-last-key: bytes equal expected (partial adds merge only, no completed_on)' ($r1.Code -eq 0 -and $r2.Code -eq 0 -and (Same-Bytes ([IO.File]::ReadAllBytes($fx.Road)) (Bytes-Of $expected $false))) "codes=$($r1.Code),$($r2.Code) $($r1.Text) $($r2.Text)"
    # --- sync-existing-completed-on: kept
    $fx = New-SyncFixture 'dated'
    $r = Sync $fx 'TASK-003' 'done' 'abc1234'
    $expected = $roadLF.Replace($oldUpd, $newUpd).Replace('"status": "todo", "completed_on": "2026-01-01", "summary": "has date"', '"status": "done", "merge": "abc1234", "completed_on": "2026-01-01", "summary": "has date"')
    Check 'sync-existing-completed-on: existing date kept, merge inserted after status' ($r.Code -eq 0 -and (Same-Bytes ([IO.File]::ReadAllBytes($fx.Road)) (Bytes-Of $expected $false))) "code=$($r.Code) $($r.Text)"
    # --- sync-string-trap and sync-space-id and sync-task-prefix
    $fx = New-SyncFixture 'trap'
    $r = Sync $fx 'Fase 0' 'done' 'abc1234'
    $okSpace = ($r.Code -eq 0) -and ([IO.File]::ReadAllText($fx.Road, $utf8)).Contains('"id": "Fase 0", "title": "With space", "status": "done", "merge": "abc1234", "completed_on": "2026-10-18" }')
    Check 'sync-space-id: id with a space is edited' $okSpace "code=$($r.Code) $($r.Text)"
    $r = Sync $fx '001' 'partial' 'abc1234'
    $tt = [IO.File]::ReadAllText($fx.Road, $utf8)
    Check 'sync-task-prefix: bare 001 resolves to TASK-001; "id"/"status" text inside a string value is never edited' ($r.Code -eq 0 -and $tt.Contains('inside a string",') -and $tt.Contains('\"status\": \"todo\" inside') -and $tt.Contains('"status": "partial",')) "code=$($r.Code) $($r.Text)"
    # --- sync-crlf and sync-bom
    foreach ($variant in @(@('crlf', $false), @('bom', $true))) {
        $vname = $variant[0]; $withBom = $variant[1]
        $text = if ($vname -eq 'crlf') { $roadLF.Replace("`n", "`r`n") } else { $roadLF }
        $enc = if ($withBom) { New-Object System.Text.UTF8Encoding($true) } else { $utf8 }
        $fx = New-SyncFixture $vname $text $enc
        $r = Sync $fx 'TASK-001' 'done' 'abc1234'
        $nlv = if ($vname -eq 'crlf') { "`r`n" } else { "`n" }
        $exp = $text.Replace($oldUpd, $newUpd).Replace(('"status": "in_progress",' + $nlv + '          "summary"'), ('"status": "done",' + $nlv + '          "merge": "abc1234",' + $nlv + '          "completed_on": "2026-10-18",' + $nlv + '          "summary"'))
        $got = [IO.File]::ReadAllBytes($fx.Road)
        Check "sync-${vname}: newline style and BOM preserved, bytes equal expected" ($r.Code -eq 0 -and (Same-Bytes $got (Bytes-Of $exp $withBom)) -and (($got.Length -ge 3 -and $got[0] -eq 0xEF) -eq $withBom)) "code=$($r.Code) $($r.Text)"
    }
    # --- refusals leave the file untouched
    $fx = New-SyncFixture 'refuse'
    $h = FileSha $fx.Road
    $cases = @(
        @('sync-unknown-id: exit 2', @('NOPE', 'done', 'abc1234'), 2),
        @('sync-duplicate-id: exit 2', @('TASK-DUP', 'done', 'abc1234'), 2),
        @('sync-bad-hash-short: exit 3', @('TASK-001', 'done', 'abc12'), 3),
        @('sync-bad-hash-nonhex: exit 3', @('TASK-001', 'done', 'zzzzzzz'), 3),
        @('sync-bad-hash-long: exit 3', @('TASK-001', 'done', ('a' * 41)), 3),
        @('sync-bad-hash-injection: exit 3', @('TASK-001', 'done', 'abc1234"},{"x'), 3),
        @('sync-bad-outcome: exit 2', @('TASK-001', 'finished', 'abc1234'), 2),
        @('sync-hostile-id-semicolon: exit 2', @('a;b', 'done', 'abc1234'), 2),
        @('sync-hostile-id-quote: exit 2', @('TASK-001"', 'done', 'abc1234'), 2),
        @('sync-hostile-id-dotdot: exit 2', @('..', 'done', 'abc1234'), 2),
        @('sync-hostile-id-nonascii: exit 2', @("T$e9d", 'done', 'abc1234'), 2),
        @('sync-hostile-id-empty: exit 2', @('', 'done', 'abc1234'), 2)
    )
    foreach ($c in $cases) {
        $r = Sync $fx $c[1][0] $c[1][1] $c[1][2]
        Check $c[0] ($r.Code -eq $c[2] -and (FileSha $fx.Road) -eq $h -and (RanCount $fx) -eq 0) "code=$($r.Code) $($r.Text)"
    }
    # --- hostile roadmap files
    foreach ($bad in @(@('malformed', '{ "phases": [ { "id": "TASK-001", "status": "todo" '), @('nul', "{`"id`": `"TASK-001`", `"status`": `"todo`"}`0"), @('empty', ''), @('notjson', 'hello'))) {
        $fx = New-SyncFixture ('bad-' + $bad[0]) $bad[1]
        $h = FileSha $fx.Road
        $r = Sync $fx 'TASK-001' 'done' 'abc1234'
        Check "sync-hostile-roadmap-$($bad[0]): exit 2, file untouched" ($r.Code -eq 2 -and (FileSha $fx.Road) -eq $h -and (RanCount $fx) -eq 0) "code=$($r.Code) $($r.Text)"
    }
    $fx = New-SyncFixture 'invalid-utf8'
    [IO.File]::WriteAllBytes($fx.Road, [byte[]]([Text.Encoding]::ASCII.GetBytes('{"id":"TASK-001","status":"todo","t":"') + [byte[]](0xFF, 0xFE, 0xFA) + [Text.Encoding]::ASCII.GetBytes('"}')))
    $h = FileSha $fx.Road
    $r = Sync $fx 'TASK-001' 'done' 'abc1234'
    Check 'sync-hostile-roadmap-invalid-utf8: exit 2, file untouched' ($r.Code -eq 2 -and (FileSha $fx.Road) -eq $h) "code=$($r.Code) $($r.Text)"
    $fx = New-SyncFixture 'oversize'
    [IO.File]::WriteAllText($fx.Road, ('{"id":"TASK-001","status":"todo","pad":"' + ('x' * 11000000) + '"}'), $utf8)
    $r = Sync $fx 'TASK-001' 'done' 'abc1234'
    Check 'sync-hostile-roadmap-oversize: 11 MB roadmap exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    $r = Run $docsSync @('-Id', 'TASK-001', '-Outcome', 'done', '-Merge', 'abc1234', '-Repo', (Join-Path $eRoot 'nowhere'))
    Check 'sync-missing-repo: exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    $r = Run $docsSync @('-Id', 'TASK-001', '-Outcome', 'done')
    Check 'sync-missing-argument: no -Merge exit 2 (real repo untouched, checked below)' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    # --- a failing status.ps1: the roadmap edit stays, the failure is visible (exit 1)
    $fx = New-SyncFixture 'statusfail'
    $r = Sync $fx 'TASK-001' 'done' 'abc1234' @() @{ SYNC_STUB_MODE = 'fail' }
    Check 'sync-status-fails: exit 1 with a one-line reason, roadmap edit kept' ($r.Code -eq 1 -and $r.Text -match 'status\.ps1' -and ([IO.File]::ReadAllText($fx.Road, $utf8)).Contains('"merge": "abc1234"')) "code=$($r.Code) $($r.Text)"
    # --- two concurrent callers on different tasks both land (read-modify-write is serialised)
    $fx = New-SyncFixture 'concurrent'
    $procs = @()
    foreach ($tid in 'TASK-001', 'TASK-002', 'TASK-003', 'TASK-004') {
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = 'powershell.exe'
        $psi.Arguments = "-NoProfile -File $(Quote-Arg $docsSync) -Id $tid -Outcome done -Merge abc1234 -Repo $(Quote-Arg $fx.Dir) -Now 2026-10-18T10:00:00+02:00"
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $procs += [Diagnostics.Process]::Start($psi)
    }
    $codes = @(); foreach ($p in $procs) { [void]$p.StandardOutput.ReadToEnd(); [void]$p.StandardError.ReadToEnd(); [void]$p.WaitForExit(120000); $codes += $p.ExitCode; $p.Dispose() }
    $final = ([IO.File]::ReadAllText($fx.Road, $utf8)) | ConvertFrom-Json
    $doneCount = @($final.phases[0].tasks | Where-Object { $_.id -in 'TASK-001', 'TASK-002', 'TASK-003', 'TASK-004' -and $_.status -eq 'done' }).Count
    Check 'sync-concurrent: four parallel callers all exit 0 and all four tasks end done (no lost update)' (($codes | Where-Object { $_ -ne 0 }).Count -eq 0 -and $doneCount -eq 4) "codes=$($codes -join ',') done=$doneCount"
    # --- sync-default: the script copied into a throwaway repo with a COPY of the real roadmap/NEXT/PROJECT_STATUS/status.ps1; defaults resolve to that repo
    $dd = Join-Path $eRoot ('default ' + $e9d)
    New-Item -ItemType Directory -Force -Path (Join-Path $dd 'docs'), (Join-Path $dd 'scripts') | Out-Null
    Copy-Item -LiteralPath $realRoadmap -Destination (Join-Path $dd 'docs/ROADMAP.json')
    Copy-Item -LiteralPath $realStatusMd -Destination (Join-Path $dd 'docs/PROJECT_STATUS.md')
    Copy-Item -LiteralPath $realNext -Destination (Join-Path $dd 'NEXT.md')
    Copy-Item -LiteralPath (Join-Path $scripts 'status.ps1') -Destination (Join-Path $dd 'scripts/status.ps1')
    Copy-Item -LiteralPath $docsSync -Destination (Join-Path $dd 'scripts/docs-sync.ps1')
    $before = [IO.File]::ReadAllText((Join-Path $dd 'docs/ROADMAP.json'), $utf8)
    $r = Run (Join-Path $dd 'scripts/docs-sync.ps1') @('-Id', 'TASK-048', '-Outcome', 'done', '-Merge', 'abc1234')
    $after = [IO.File]::ReadAllText((Join-Path $dd 'docs/ROADMAP.json'), $utf8)
    $bl = $before -split "`n"; $al = $after -split "`n"
    $changed = @(0..([Math]::Min($bl.Count, $al.Count) - 1) | Where-Object { $bl[$_] -ne $al[$_] })
    Check 'sync-default: real-roadmap copy, defaults only: exit 0, same line count, exactly 2 lines differ (updated_at + the task line), parses as JSON' ($r.Code -eq 0 -and $bl.Count -eq $al.Count -and $changed.Count -eq 2 -and $al[$changed[1]] -match '"id": "TASK-048".*"status": "done", "merge": "abc1234", "completed_on": "\d{4}-\d{2}-\d{2}"' -and ($null -ne ($after | ConvertFrom-Json))) "code=$($r.Code) changed=$($changed.Count) $($r.Text)"
    $rc = Run (Join-Path $dd 'scripts/status.ps1') @('-Check')
    Check 'sync-default: status.ps1 ran (the copy of NEXT.md/PROJECT_STATUS.md is current: status.ps1 -Check passes)' ($rc.Code -eq 0 -and $r.Text -match 'STATUS UPDATED') "check=$($rc.Code) $($rc.Text)"
    Check 'sync-default: CHANGELOG-DECISIONS.md not created or touched' (-not (Test-Path -LiteralPath (Join-Path $dd 'CHANGELOG-DECISIONS.md')))
    $r = Run (Join-Path $dd 'scripts/docs-sync.ps1') @('-Id', 'TASK-048', '-Outcome', 'done', '-Merge', 'abc1234')
    Check 'sync-default: second run NO CHANGE' ($r.Code -eq 0 -and $r.Text -match 'NO CHANGE') "code=$($r.Code) $($r.Text)"
    }   # end of $runE

    if ($runD -or $runE) {
    # ================================================================================================================
    # isolation of sections D/E: real docs, handoffs dir and repo state untouched
    # ================================================================================================================
    Check 'isolation D/E: real ROADMAP.json, NEXT.md and PROJECT_STATUS.md untouched' (((FileSha $realRoadmap) + (FileSha $realNext) + (FileSha $realStatusMd)) -eq $realDocsBefore)
    $hoAfter = if (Test-Path -LiteralPath $realHandoffs) { (@(Get-ChildItem -LiteralPath $realHandoffs -Force | ForEach-Object { "$($_.Name):$($_.Length):$($_.LastWriteTimeUtc.Ticks)" }) -join '|') } else { '<none>' }
    Check 'isolation D/E: real handoffs dir untouched' ($hoAfter -eq $realHandoffsBefore)
    Check 'isolation D/E: real repo branches and working tree status unchanged' ((((G $repoRoot @('branch', '--list')).Out -join '|') + ((G $repoRoot @('status', '--porcelain')).Out -join '|')) -eq $realGitStateBefore)
    }


    # ================================================================================================================
    # isolation: nothing outside the throwaway tree changed
    # ================================================================================================================
    $realAfter = if (Test-Path -LiteralPath $realBriefsDir) { (@(Get-ChildItem -LiteralPath $realBriefsDir -Force | ForEach-Object { $_.Name }) -join '|') } else { '<none>' }
    Check 'isolation: real briefs dir untouched' ($realAfter -eq $realBefore)
    Check 'isolation: real repo worktree list untouched' (((G $repoRoot @('worktree', 'list', '--porcelain')).Out -join '|') -eq $realWorktreesBefore)
    Check 'isolation: real ledger.md untouched' ($(if (Test-Path -LiteralPath $realLedgerPath) { (Get-FileHash -LiteralPath $realLedgerPath -Algorithm SHA256).Hash } else { '<none>' }) -eq $realLedgerBefore)
    Check 'isolation: real sessions close-task.log untouched' ($(if (Test-Path -LiteralPath $realSessionsLog) { (Get-Item -LiteralPath $realSessionsLog).Length } else { -1 }) -eq $realLogBefore)
}
finally {
    if (Test-Path -LiteralPath $tmp) {
        $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        # the fixture repo owns worktrees; prune them first so removal does not trip over git locks
        Get-ChildItem -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { -not $_.PSIsContainer -and $_.IsReadOnly } | ForEach-Object { $_.IsReadOnly = $false }
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
        $ErrorActionPreference = $p
    }
}

if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
