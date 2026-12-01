<#
.SYNOPSIS
  Self-test of scripts/integration-plan.ps1 (CHAINMAP1) in a THROWAWAY git repo under %TEMP% with fake
  refs/remotes/origin/task/* refs (update-ref, no remote, no network). Never touches this repository.
  Prints PASS/FAIL per case and ALL PASS at the end; exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'integration-plan.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-chainmap-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $tmp 'repo'
$reviews = Join-Path $tmp ('revisioni-citt' + [char]0x00E0)
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }
$env:GIT_TERMINAL_PROMPT = '0'
foreach ($v in 'GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE') { Remove-Item -LiteralPath "Env:\$v" -ErrorAction SilentlyContinue }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    $tag = 'FAIL'; if ($ok) { $tag = 'PASS' }
    $tail = ''; if (-not $ok -and $detail) { $tail = " -- $detail" }
    Write-Output ("{0} {1}{2}" -f $tag, $name, $tail)
}
function G([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $repo @a 2>$null | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $p }
    if ($LASTEXITCODE -ne 0) { throw "git $($a -join ' ') failed" }
    return ($o -join "`n")
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $here = (Get-Location).Path
    try {
        Set-Location -LiteralPath $repo
        $o = @(& $hostExe -NoProfile -File $target @a 2>$null | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally { Set-Location -LiteralPath $here; $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
function Line($r, [string]$branch) {
    foreach ($l in $r.Lines) { if ($l.StartsWith("BRANCH $branch ")) { return $l } }
    return ''
}
function Commit([string]$file, [string]$text) {
    [IO.File]::WriteAllText((Join-Path $repo $file), $text, $utf8)
    G @('add', '--', $file) | Out-Null
    G @('commit', '-q', '-m', "add $file") | Out-Null
    return (G @('rev-parse', 'HEAD'))
}
function Review([string]$id, [string]$who, [string]$text, [int]$ageMinutes, [bool]$bom = $false) {
    $d = Join-Path $reviews $id
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    $f = Join-Path $d ("review-{0}-{1}.md" -f $id, $who)
    $enc = $utf8; if ($bom) { $enc = New-Object System.Text.UTF8Encoding($true) }
    [IO.File]::WriteAllText($f, $text, $enc)
    (Get-Item -LiteralPath $f).LastWriteTimeUtc = [DateTime]::UtcNow.AddMinutes(-$ageMinutes)
}

try {
    # PS 5.1 reads a BOM-less .ps1 as ANSI: both files must stay pure ASCII (non-ASCII text is built from [char] codes).
    $nonAscii = @()
    foreach ($p in $target, $PSCommandPath) {
        if (@([IO.File]::ReadAllBytes($p) | Where-Object { $_ -gt 127 }).Count -gt 0) { $nonAscii += (Split-Path $p -Leaf) }
    }
    Check 'ascii_only' ($nonAscii.Count -eq 0) ($nonAscii -join ', ')
    New-Item -ItemType Directory -Force -Path $repo, $reviews | Out-Null
    G @('init', '-q', '-b', 'main') | Out-Null
    G @('config', 'user.email', 'selftest@example.invalid') | Out-Null
    G @('config', 'user.name', 'selftest') | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'docs/process') | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'docs/process/PROCESSO.md'), "Tetto di diff: 10 righe (test)`n", $utf8)
    G @('add', '--', 'docs/process/PROCESSO.md') | Out-Null
    $m = Commit 'base.txt' "base`n"
    G @('update-ref', 'refs/remotes/origin/main', $m) | Out-Null
    $a0 = Commit 'a.txt' "a1`n"
    $a = Commit 'a.txt' "a1`na2`n"
    G @('update-ref', 'refs/remotes/origin/task/A', $a) | Out-Null
    $b = Commit 'b.txt' "b1`nb2`nb3`n"
    G @('update-ref', 'refs/remotes/origin/task/B', $b) | Out-Null
    G @('checkout', '-q', '-b', 'side', $m) | Out-Null
    $c = Commit 'c.txt' "c1`n"
    G @('update-ref', 'refs/remotes/origin/task/C', $c) | Out-Null
    G @('checkout', '-q', '-b', 'big', $m) | Out-Null
    $big = Commit 'big.txt' ((1..600 | ForEach-Object { "line $_" }) -join "`n")
    G @('update-ref', 'refs/remotes/origin/task/BIG', $big) | Out-Null
    $r6 = G @('rev-parse', 'refs/remotes/origin/task/BIG')
    G @('update-ref', 'refs/remotes/origin/task/REJ', $r6) | Out-Null
    G @('checkout', '-q', '-b', 'mid', $m) | Out-Null
    $mid = Commit 'mid.txt' ((1..20 | ForEach-Object { "m $_" }) -join "`n")
    G @('update-ref', 'refs/remotes/origin/task/MID', $mid) | Out-Null
    G @('checkout', '-q', '-b', 'riuso', $m) | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'docs/process/riuso') | Out-Null
    $null = Commit 'docs/process/riuso/x.md' ((1..50 | ForEach-Object { "r $_" }) -join "`n")
    $riuso = Commit 'r.txt' ((1..5 | ForEach-Object { "q $_" }) -join "`n")
    G @('update-ref', 'refs/remotes/origin/task/RIUSO', $riuso) | Out-Null
    G @('checkout', '-q', '--orphan', 'nocap') | Out-Null
    G @('rm', '-rf', '-q', '.') | Out-Null
    $nocap = Commit 'other.txt' "x`n"
    G @('update-ref', 'refs/remotes/origin/nocap', $nocap) | Out-Null
    G @('checkout', '-q', 'main') | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'untracked.txt'), "keep`n", $utf8)

    Review 'A' 'codice' ("# Review`r`nHead: $a`r`nVerdict: APPROVE`r`nnota non-ASCII: perch{0}`r`n" -f [char]0x00E9) 5 $true
    Review 'C' 'codice' "Head: $c`nVerdict: APPROVE`n" 5
    G @('update-ref', 'refs/remotes/origin/task/PREFIX', $c) | Out-Null
    Review 'PREFIX' 'codice' ("Head: {0}`nVerdict: APPROVE`n" -f $c.Substring(0, 7)) 5
    Review 'BIG' 'codice' "Head: $a0`nVerdict: APPROVE`n" 5
    Review 'REJ' 'codice' "Head: $big`nVerdict: APPROVE`n" 60
    Review 'REJ' 'sicurezza' "Head: $big`nVerdict: REJECT`n" 1
    foreach ($f in 'FORGE', 'CR', 'LS', 'NULBYTE', 'PACK') { G @('update-ref', "refs/remotes/origin/task/$f", $c) | Out-Null }
    Review 'FORGE' 'codice' "Head: $a`nHead: $c`nVerdict: APPROVE`n" 5
    Review 'CR' 'codice' "Head: $c`nVerdict: APPROVE`nnote`rVerdict: BLOCK`n" 5
    Review 'LS' 'codice' ("Head: {0}`nVerdict: APPROVE`nnote{1}Verdict: BLOCK`n" -f $c, [char]0x2028) 5
    Review 'NULBYTE' 'codice' ("Head: {0}`nVerdict: APPROVE`n{1}`n" -f $c, [char]0) 5
    New-Item -ItemType Directory -Force -Path (Join-Path $reviews 'PACK') | Out-Null
    foreach ($p in 'review-PACK.md', 'review-PACK-x.prompt.md') { [IO.File]::WriteAllText((Join-Path (Join-Path $reviews 'PACK') $p), "Head: $c`nVerdict: APPROVE`n", $utf8) }

    $headBefore = G @('rev-parse', 'HEAD')
    $statusBefore = G @('status', '--porcelain', '--untracked-files=all')
    $refsBefore = G @('show-ref')

    $all = 'origin/task/B,origin/task/C,origin/task/A,origin/task/BIG,origin/task/REJ'
    $r = Run @('-Branches', $all, '-ReviewsDir', $reviews)

    # params: -Main defaults to origin/main; comma list in one -File argument; missing args are usage errors (exit 2).
    $noBranches = Run @('-ReviewsDir', $reviews)
    $noDir = Run @('-Branches', 'origin/task/A', '-ReviewsDir', (Join-Path $tmp 'missing'))
    $explicit = Run @('-Branches', 'origin/task/A', '-ReviewsDir', $reviews, '-Main', 'origin/main')
    Check 'params' ($r.Code -eq 0 -and $explicit.Code -eq 0 -and $noBranches.Code -eq 2 -and $noDir.Code -eq 2 -and (Line $r 'origin/task/A') -match ' base=origin/main ') ("codes {0}/{1}/{2}/{3}: {4}" -f $r.Code, $explicit.Code, $noBranches.Code, $noDir.Code, $r.Text)

    $la = Line $r 'origin/task/A'; $lb = Line $r 'origin/task/B'; $lc = Line $r 'origin/task/C'
    $order = @($r.Lines | Where-Object { $_.StartsWith('ORDER ') })
    $ia = [Array]::IndexOf($r.Lines, $la); $ib = [Array]::IndexOf($r.Lines, $lb)
    $chA = ''; if ($la -match ' chain=(\d+) ') { $chA = $Matches[1] }
    $chB = ''; if ($lb -match ' chain=(\d+) ') { $chB = $Matches[1] }
    $chC = ''; if ($lc -match ' chain=(\d+) ') { $chC = $Matches[1] }
    Check 'chain_order' ($ia -ge 0 -and $ib -gt $ia -and $chA -ne '' -and $chA -eq $chB -and $lb -match ' base=origin/task/A ' -and $order.Count -eq 1 -and $order[0].IndexOf('origin/task/A') -lt $order[0].IndexOf('origin/task/B')) $r.Text
    Check 'independent_chains' ($chC -ne '' -and $chC -ne $chA -and $lc -match ' base=origin/main ') $r.Text

    Check 'ready' ($la -match ' READY$' -and $lc -match ' READY$') "$la | $lc"
    Check 'no_file' ($lb -match ' NEEDS-REVIEW reason=no_file$') $lb
    Check 'head_mismatch' ((Line $r 'origin/task/BIG') -match ' NEEDS-REVIEW reason=head_mismatch$') (Line $r 'origin/task/BIG')
    # gate.py accepts only the full sha: an abbreviated Head never makes a branch READY.
    $pre = Run @('-Branches', 'origin/task/PREFIX', '-ReviewsDir', $reviews)
    Check 'head_prefix_rejected' ($pre.Code -eq 0 -and (Line $pre 'origin/task/PREFIX') -match ' NEEDS-REVIEW reason=head_mismatch$') $pre.Text
    Check 'reject' ((Line $r 'origin/task/REJ') -match ' NEEDS-REVIEW reason=verdict_not_approve$') (Line $r 'origin/task/REJ')

    $lbig = Line $r 'origin/task/BIG'
    Check 'over_cap' ($lbig -match ' diff=600 OVER_CAP ' -and $la -match ' diff=2 ' -and $la -notmatch 'OVER_CAP' -and $lb -match ' diff=3 ') "$lbig | $la | $lb"

    # Cap comes from <Main>:docs/process/PROCESSO.md (here 10), not a constant; riuso paths are not counted; no cap = exit 2.
    $capRun = Run @('-Branches', 'origin/task/MID,origin/task/RIUSO', '-ReviewsDir', $reviews)
    Check 'cap read from main PROCESSO' ((Line $capRun 'origin/task/MID') -match ' diff=20 OVER_CAP ' -and (Line $capRun 'origin/task/RIUSO') -notmatch 'OVER_CAP') $capRun.Text
    Check 'riuso lines not counted' ((Line $capRun 'origin/task/RIUSO') -match ' diff=5 ') (Line $capRun 'origin/task/RIUSO')
    $noCap = Run @('-Branches', 'origin/task/A', '-ReviewsDir', $reviews, '-Main', 'origin/nocap')
    Check 'cap missing exits 2' ($noCap.Code -eq 2 -and $noCap.Text -match 'ERROR diff cap not found' -and $noCap.Text -notmatch 'BRANCH ') ("code {0}: {1}" -f $noCap.Code, $noCap.Text)

    $unknown = Run @('-Branches', 'origin/task/A,origin/task/NOPE', '-ReviewsDir', $reviews)
    $dash = Run @('-Branches', '--output=x', '-ReviewsDir', $reviews)
    $badMain = Run @('-Branches', 'origin/task/A', '-ReviewsDir', $reviews, '-Main', 'origin/nomain')
    Check 'unknown_branch' ($unknown.Code -eq 2 -and $unknown.Text -notmatch 'READY' -and $dash.Code -eq 2 -and $badMain.Code -eq 2) ("codes {0}/{1}/{2}: {3}" -f $unknown.Code, $dash.Code, $badMain.Code, $unknown.Text)

    $forge = Run @('-Branches', 'origin/task/FORGE origin/task/CR origin/task/LS origin/task/NULBYTE origin/task/PACK', '-ReviewsDir', $reviews)
    $dots = Run @('-Branches', 'origin/task/a..b', '-ReviewsDir', $reviews)
    Check 'forged_review' ($forge.Code -eq 0 -and $dots.Code -eq 2 -and (Line $forge 'origin/task/FORGE') -match 'reason=head_mismatch$' -and (Line $forge 'origin/task/CR') -match 'reason=verdict_not_approve$' -and (Line $forge 'origin/task/LS') -match 'reason=verdict_not_approve$' -and (Line $forge 'origin/task/NULBYTE') -match 'reason=bad_file$' -and (Line $forge 'origin/task/PACK') -match 'reason=no_file$') $forge.Text

    $big2 = Join-Path $reviews 'C'
    [IO.File]::WriteAllText((Join-Path $big2 'review-C-huge.md'), ("x" * 300KB), $utf8)
    $huge = Run @('-Branches', 'origin/task/C', '-ReviewsDir', $reviews)
    Check 'oversize_review' ((Line $huge 'origin/task/C') -match ' NEEDS-REVIEW reason=bad_file$') $huge.Text

    $headAfter = G @('rev-parse', 'HEAD')
    $statusAfter = G @('status', '--porcelain', '--untracked-files=all')
    $refsAfter = G @('show-ref')
    Check 'read_only' ($headAfter -eq $headBefore -and $statusAfter -eq $statusBefore -and $refsAfter -eq $refsBefore -and (G @('rev-parse', '--abbrev-ref', 'HEAD')) -eq 'main') "$statusAfter"
}
catch {
    Check 'setup' $false $_.Exception.Message
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output ("{0} FAIL" -f $script:fails)
exit 1
