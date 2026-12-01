<#
.SYNOPSIS
  Shape self-test of the BESTPRACT1 research report (docs/cloud-reports/BESTPRACT1-research.md).
  S1 sections, S2 table header and consecutive rows (>= 15), S3 risk/effort values, S4 source URL and file-to-change cell,
  S5 rejected-ideas bullets, S6 branch diff limited to the task files. The checks parse ANY report of this shape; mutation
  cases run on hand-made samples under the temp dir (nothing in the repo is written).
  Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
  -ReportPath checks another report; -SkipDiff skips S6 (used when checking a report outside its branch).
#>
param([string]$ReportPath = '', [switch]$SkipDiff)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $ReportPath) { $ReportPath = Join-Path $repo 'docs/cloud-reports/BESTPRACT1-research.md' }
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$header = '| # | improvement | benefit | risk | effort | file to change | source URL |'

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Lines of one "## <title>" section (until the next "## " heading), or $null when the section is missing.
function Get-Section([string[]]$lines, [string]$title) {
    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim() -eq "## $title") { $start = $i; break } }
    if ($start -lt 0) { return $null }
    $out = New-Object System.Collections.Generic.List[string]
    for ($j = $start + 1; $j -lt $lines.Count; $j++) {
        if ($lines[$j] -match '^##\s') { break }
        $out.Add($lines[$j])
    }
    return , $out.ToArray()
}

function Split-Row([string]$line) {
    $t = $line.Trim()
    if (-not ($t.StartsWith('|') -and $t.EndsWith('|'))) { return $null }
    return , @($t.Substring(1, $t.Length - 2).Split('|') | ForEach-Object { $_.Trim() })
}

function Test-FileCell([string]$cell, [string]$root) {
    $v = $cell.Replace('`', '').Trim()
    if ($v -match '^NEW\s+(\S+)$') {
        $np = $Matches[1]
        if ($np -notmatch '^[A-Za-z0-9._\-][A-Za-z0-9._\-/]*$' -or $np -match '\.\.') { return $false }
        return (-not (Test-Path -LiteralPath (Join-Path $root $np)))
    }
    if (-not $v -or $v -match '\s' -or $v -match '\.\.' -or [IO.Path]::IsPathRooted($v)) { return $false }
    return (Test-Path -LiteralPath (Join-Path $root $v))
}

# Returns a hashtable case -> error text ('' = pass) for S1..S5 of the report at $path.
function Test-Report([string]$path, [string]$root) {
    $r = [ordered]@{ S1 = ''; S2 = ''; S3 = ''; S4 = ''; S5 = '' }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        foreach ($k in @($r.Keys)) { $r[$k] = "report not found: $path" }
        return $r
    }
    $lines = [IO.File]::ReadAllLines($path, $utf8)
    $src = Get-Section $lines 'Sources consulted'
    $imp = Get-Section $lines 'Improvements'
    $rej = Get-Section $lines 'Rejected ideas'
    $missing = @(@{ n = 'Sources consulted'; s = $src }, @{ n = 'Improvements'; s = $imp }, @{ n = 'Rejected ideas'; s = $rej } | Where-Object { $null -eq $_.s } | ForEach-Object { $_.n })
    if ($missing.Count) { $r.S1 = 'missing section(s): ' + ($missing -join ', ') }
    elseif (-not $src) { $r.S1 = 'Sources consulted is empty' }
    else {
        $srcBullets = @($src | Where-Object { $_ -match '^\s*[-*]\s' })
        if (-not $srcBullets.Count) { $r.S1 = 'Sources consulted has no bullet' }
        $bad = @($srcBullets | Where-Object { $_ -notmatch 'https?://\S+' -or $_ -notmatch '\b\d{4}-\d{2}-\d{2}\b' })
        if ($bad.Count) { $r.S1 = "source bullet without URL or date: $($bad[0].Trim())" }
    }
    if ($null -eq $imp) { $r.S2 = $r.S3 = $r.S4 = 'no Improvements section' }
    else {
        $tbl = @($imp | Where-Object { $_.Trim().StartsWith('|') })
        $rows = @()
        if ($tbl.Count -lt 2 -or ($tbl[0].Trim() -replace '\s+', ' ') -ne $header) { $r.S2 = 'table header differs from: ' + $header }
        elseif ($tbl[1] -notmatch '^\s*\|(\s*:?-{3,}:?\s*\|){7}\s*$') { $r.S2 = 'second table line is not a 7-column separator' }
        else { $rows = @($tbl | Select-Object -Skip 2) }
        if (-not $r.S2) {
            if ($rows.Count -lt 15) { $r.S2 = "only $($rows.Count) data rows (need >= 15)" }
            for ($i = 0; $i -lt $rows.Count -and -not $r.S2; $i++) {
                $c = Split-Row $rows[$i]
                if ($null -eq $c -or $c.Count -ne 7) { $r.S2 = "row $($i + 1) does not have 7 cells" }
                elseif ($c[0] -ne [string]($i + 1)) { $r.S2 = "row $($i + 1) is numbered '$($c[0])'" }
                elseif (-not $c[1]) { $r.S2 = "row $($i + 1) has an empty improvement" }
            }
        }
        $s3 = New-Object System.Collections.Generic.List[string]
        $s4 = New-Object System.Collections.Generic.List[string]
        foreach ($row in $rows) {
            $c = Split-Row $row
            if ($null -eq $c -or $c.Count -ne 7) { continue }
            if ($c[3] -cnotin @('low', 'med', 'high')) { $s3.Add("row $($c[0]) risk '$($c[3])'") }
            if ($c[4] -cnotin @('S', 'M', 'L')) { $s3.Add("row $($c[0]) effort '$($c[4])'") }
            if ($c[6] -notmatch 'https?://[^\s)<>|]+\.[^\s)<>|]+') { $s4.Add("row $($c[0]) has no http(s) URL") }
            if (-not (Test-FileCell $c[5] $root)) { $s4.Add("row $($c[0]) file to change '$($c[5])'") }
        }
        if (-not $rows.Count -and -not $r.S3) { $r.S3 = 'no data rows' }
        if ($s3.Count) { $r.S3 = $s3[0] }
        if (-not $rows.Count -and -not $r.S4) { $r.S4 = 'no data rows' }
        if ($s4.Count) { $r.S4 = $s4[0] }
    }
    if ($null -eq $rej) { $r.S5 = 'no Rejected ideas section' }
    else {
        $n = @($rej | Where-Object { $_ -match '^\s*[-*]\s+\S' }).Count
        if ($n -lt 3) { $r.S5 = "only $n rejected-idea bullets (need >= 3)" }
    }
    return $r
}

# --- 1. the real report (S1..S5) ---
$res = Test-Report $ReportPath $repo
foreach ($k in $res.Keys) { Check "$k report" (-not $res[$k]) $res[$k] }

# --- 2. S6: only the task files differ from origin/main ---
if (-not $SkipDiff) {
    $allowed = @('docs/cloud-reports/BESTPRACT1-research.md', 'scripts/tests/bestpract1-report-selftest.ps1', 'docs/cloud-reports/BESTPRACT1.md')
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $names = @(& git -C $repo diff --name-only origin/main 2>&1 | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
    $code = $LASTEXITCODE
    $untracked = @(& git -C $repo ls-files --others --exclude-standard 2>&1 | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
    $ErrorActionPreference = $p
    $extra = @(($names + $untracked) | Where-Object { $_ -notin $allowed } | Select-Object -Unique)
    Write-Output ('S6 listing: ' + $(if ($names.Count) { $names -join ', ' } else { '(empty)' }))
    Check 'S6 diff only task files' ($code -eq 0 -and -not $extra.Count) $(if ($code -ne 0) { "git diff exit $code" } else { 'extra: ' + ($extra -join ', ') })
}

# --- 3. mutation cases on hand-made samples (throwaway dir) ---
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('bestpract1-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $existing = 'CLAUDE.md'
    $good = New-Object System.Collections.Generic.List[string]
    $good.AddRange([string[]]@('# Sample', '', '## Sources consulted', '- https://example.org/a (read 2026-01-02)', '', '## Improvements', $header, '|---|---|---|---|---|---|---|'))
    for ($i = 1; $i -le 16; $i++) {
        $file = if ($i % 2) { $existing } else { "NEW docs/sample-$i.md" }
        $risk = @('low', 'med', 'high')[$i % 3]
        $eff = @('S', 'M', 'L')[$i % 3]
        $good.Add("| $i | Do action $i. | gain $i | $risk | $eff | $file | https://example.org/doc$i |")
    }
    $good.AddRange([string[]]@('', '## Rejected ideas', '- idea one: reason', '- idea two: reason', '- idea three: reason'))
    function Write-Sample([string]$name, [string[]]$content) {
        $f = Join-Path $tmp $name
        [IO.File]::WriteAllLines($f, $content, $utf8)
        return $f
    }
    # $red must turn red; $cascade lists cases that may turn red as a consequence (e.g. no table -> no rows to check).
    function Expect([string]$case, [string]$name, [string[]]$content, [string]$red, [string[]]$cascade = @()) {
        $r = Test-Report (Write-Sample $name $content) $repo
        $others = @($r.Keys | Where-Object { $_ -ne $red -and $_ -notin $cascade -and $r[$_] })
        if ($red) { Check $case ([bool]$r[$red] -and -not $others.Count) $(if ($r[$red]) { "also red: $($others -join ',')" } else { "$red stayed green" }) }
        else { Check $case (-not $others.Count) ('red: ' + (@($others | ForEach-Object { "$_=$($r[$_])" }) -join '; ')) }
        if ($red -and $r[$red]) { Write-Output "  red line: $red $($r[$red])" }
    }
    $g = $good.ToArray()
    Expect 'sample good passes' 'good.md' $g ''
    Expect 'S1 red without Rejected section' 's1.md' @($g | Where-Object { $_ -ne '## Rejected ideas' }) 'S1' @('S5')
    Expect 'S1 red on source without date' 's1b.md' @($g | ForEach-Object { if ($_ -like '- https://example.org/a*') { '- https://example.org/a' } else { $_ } }) 'S1'
    Expect 'S2 red when a row is deleted' 's2.md' @($g | Where-Object { $_ -notlike '| 3 |*' }) 'S2'
    $short = @($g | Where-Object { $_ -notmatch '^\| 1[0-6] \|' -and $_ -notmatch '^\| (9) \|' })
    Expect 'S2 red under 15 rows' 's2b.md' $short 'S2'
    Expect 'S2 red on wrong header' 's2c.md' @($g | ForEach-Object { if ($_ -eq $header) { '| # | improvement | benefit | risk | effort | file | source URL |' } else { $_ } }) 'S2' @('S3', 'S4')
    Expect 'S3 red on effort big' 's3.md' @($g | ForEach-Object { if ($_ -like '| 4 |*') { $_ -replace '\| (S|M|L) \|', '| big |' } else { $_ } }) 'S3'
    Expect 'S3 red on risk medium' 's3b.md' @($g | ForEach-Object { if ($_ -like '| 5 |*') { $_ -replace '\| (low|med|high) \|', '| medium |' } else { $_ } }) 'S3'
    Expect 'S4 red on blank URL' 's4.md' @($g | ForEach-Object { if ($_ -like '| 6 |*') { $_ -replace 'https://example\.org/doc6', '' } else { $_ } }) 'S4'
    Expect 'S4 red on missing file path' 's4b.md' @($g | ForEach-Object { if ($_ -like '| 7 |*') { $_ -replace [regex]::Escape($existing), 'no/such/file.txt' } else { $_ } }) 'S4'
    Expect 'S4 red on NEW without path' 's4c.md' @($g | ForEach-Object { if ($_ -like '| 8 |*') { $_ -replace 'NEW docs/sample-8\.md', 'NEW' } else { $_ } }) 'S4'
    Expect 'S4 red on NEW rooted path' 's4d.md' @($g | ForEach-Object { if ($_ -like '| 10 |*') { $_ -replace 'NEW docs/sample-10\.md', 'NEW /etc/x' } else { $_ } }) 'S4'
    Expect 'S4 red on NEW existing path' 's4e.md' @($g | ForEach-Object { if ($_ -like '| 12 |*') { $_ -replace 'NEW docs/sample-12\.md', "NEW $existing" } else { $_ } }) 'S4'
    Expect 'S5 red with 2 bullets' 's5.md' @($g | Where-Object { $_ -ne '- idea three: reason' }) 'S5'
    $r = Test-Report (Join-Path $tmp 'absent.md') $repo
    Check 'missing report is red' ([bool]$r.S1)
    if (Test-Path -LiteralPath $ReportPath -PathType Leaf) {
        $real = [IO.File]::ReadAllLines($ReportPath, $utf8)
        Expect 'real report minus row 2 is red' 'real-s2.md' @($real | Where-Object { $_ -notmatch '^\|\s*2\s*\|' }) 'S2'
    }
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

if ($script:fails) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
