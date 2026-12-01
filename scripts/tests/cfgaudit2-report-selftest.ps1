<#
.SYNOPSIS
  Shape self-test of the CFGAUDIT2 audit report (docs/cloud-reports/CFGAUDIT2-audit.md).
  S1 sections, S2 findings table, S3 file:line cells resolve at base, S4 exact-fix cells,
  S5 covered groups, S6 diff limited to the deliverables. Every check is generic: mutated and
  hand-made bad samples are written to a throwaway dir under %TEMP% and must be rejected.
  Exit 0 ALL PASS, 1 any FAIL, 2 usage error.
#>
param(
    [string]$ReportPath = '',
    [string]$Base = 'origin/main'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $ReportPath) { $ReportPath = Join-Path $repo 'docs/cloud-reports/CFGAUDIT2-audit.md' }
$script:fails = 0
$script:lineCache = @{}
$utf8 = New-Object System.Text.UTF8Encoding($false)

# File groups named in the CFGAUDIT2 brief; each must appear in "## Covered files".
$groups = @('scripts/*.ps1', 'scripts/hooks/', 'scripts/rz/', 'scripts/rz.ps1', 'docs/process/briefs/',
    '.claude/agents/revisore-', 'docs/process/reviewer-routing.json', 'docs/process/cloud-prompt.md',
    'scripts/cloud-parity-check.ps1', 'docs/process/cloud-parity.hashes')
$sections = @('Covered files', 'Findings', 'Not checked')
$vague = '^(consider|maybe|review|investigate)\b'

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    $tag = 'FAIL'
    if ($ok) { $tag = 'PASS' }
    $tail = ''
    if (-not $ok -and $detail) { $tail = " -- $detail" }
    Write-Output ("{0} {1}{2}" -f $tag, $name, $tail)
}

function Get-Section([string[]]$lines, [string]$title) {
    $out = New-Object System.Collections.Generic.List[string]
    $in = $false
    foreach ($l in $lines) {
        if ($l -match '^##\s+(.+?)\s*$') {
            $in = ($Matches[1] -eq $title)
            continue
        }
        if ($in) { $out.Add($l) }
    }
    return , $out.ToArray()
}

function Split-Row([string]$row) {
    $t = $row.Trim()
    if ($t.StartsWith('|')) { $t = $t.Substring(1) }
    if ($t.EndsWith('|') -and -not $t.EndsWith('\|')) { $t = $t.Substring(0, $t.Length - 1) }
    return , @([regex]::Split($t, '(?<!\\)\|') | ForEach-Object { $_.Trim() })
}

function Get-BaseLineCount([string]$path) {
    if ($script:lineCache.ContainsKey($path)) { return $script:lineCache[$path] }
    $n = -1
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $txt = & git -C $repo show ("{0}:{1}" -f $Base, $path) 2>$null
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $p }
    if ($code -eq 0) { $n = @($txt).Count }
    $script:lineCache[$path] = $n
    return $n
}

# Returns the list of failed case ids (S1..S5) for a report file; empty list = valid.
function Test-Report([string]$path) {
    $bad = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $bad.Add('S1'); $bad.Add('S2'); $bad.Add('S3'); $bad.Add('S4'); $bad.Add('S5'); return $bad.ToArray() }
    $lines = [regex]::Split([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8), '\r?\n')
    $heads = @($lines | Where-Object { $_ -match '^##\s+' } | ForEach-Object { ($_ -replace '^##\s+', '').Trim() })
    foreach ($s in $sections) { if ($heads -notcontains $s) { $bad.Add('S1'); break } }

    $rows = @((Get-Section $lines 'Findings') | Where-Object { $_.Trim().StartsWith('|') })
    $okTable = $rows.Count -ge 2
    $data = @()
    if ($okTable) {
        $hdr = Split-Row $rows[0]
        $want = @('Rank', 'file:line', 'problem', 'exact fix')
        if ($hdr.Count -ne 4) { $okTable = $false }
        else { for ($i = 0; $i -lt 4; $i++) { if ($hdr[$i] -ne $want[$i]) { $okTable = $false } } }
        if ((Split-Row $rows[1]) -join '' -notmatch '^[-:\s]+$') { $okTable = $false }
        if ($rows.Count -gt 2) { $data = @($rows[2..($rows.Count - 1)] | ForEach-Object { , (Split-Row $_) }) }
    }
    if ($data.Count -lt 12) { $okTable = $false }
    $rank = 0
    foreach ($c in $data) {
        $rank++
        if ($c.Count -ne 4) { $okTable = $false; continue }
        if ($c[0] -ne [string]$rank) { $okTable = $false }
        if ($c[2] -cnotmatch '^(HIGH|MED|LOW)\b') { $okTable = $false }
    }
    if (-not $okTable) { $bad.Add('S2') }

    $okLoc = $data.Count -gt 0
    $okFix = $data.Count -gt 0
    foreach ($c in $data) {
        if ($c.Count -ne 4) { $okLoc = $false; $okFix = $false; continue }
        $loc = $c[1].Trim('`', ' ')
        if ($loc -notmatch '^(.+):(\d+)$') { $okLoc = $false }
        else {
            $f = $Matches[1]; $ln = [int]$Matches[2]
            if ($f -match '(^|[\\/])\.\.([\\/]|$)' -or [IO.Path]::IsPathRooted($f)) { $okLoc = $false }
            else {
                $n = Get-BaseLineCount $f
                if ($n -lt 1 -or $ln -lt 1 -or $ln -gt $n) { $okLoc = $false }
            }
        }
        $fx = $c[3].Trim().TrimStart('`', '"', "'", '*', ' ')
        if (-not $fx -or $fx -match $vague) { $okFix = $false }
    }
    if (-not $okLoc) { $bad.Add('S3') }
    if (-not $okFix) { $bad.Add('S4') }

    $cov = (Get-Section $lines 'Covered files') -join "`n"
    $bullets = @((Get-Section $lines 'Covered files') | Where-Object { $_ -match '^\s*[-*]\s+\S' })
    $okCov = $bullets.Count -gt 0
    foreach ($b in $bullets) { if ($b -notmatch '\d+\s+lines?') { $okCov = $false } }
    foreach ($g in $groups) { if ($cov.IndexOf($g, [StringComparison]::Ordinal) -lt 0) { $okCov = $false } }
    if (-not $okCov) { $bad.Add('S5') }
    return $bad.ToArray()
}

function Write-Sample([string]$name, [string[]]$lines) {
    $p = Join-Path $script:tmp $name
    [IO.File]::WriteAllText($p, (($lines -join "`r`n") + "`r`n"), $utf8)
    return $p
}

# --- real report --------------------------------------------------------------
$res = @(Test-Report $ReportPath)
foreach ($id in @('S1', 'S2', 'S3', 'S4', 'S5')) {
    Check ("{0} report {1}" -f $id, $ReportPath) ($res -notcontains $id) 'shape check failed'
}

# S6: only the deliverables differ from base (committed, staged, unstaged and untracked).
$p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
try {
    $changed = @(& git -C $repo diff --name-only $Base 2>$null)
    $gitOk = ($LASTEXITCODE -eq 0)
    $changed += @(& git -C $repo ls-files --others --exclude-standard 2>$null)
    $gitOk = $gitOk -and ($LASTEXITCODE -eq 0)
}
finally { $ErrorActionPreference = $p }
$allowed = @('docs/cloud-reports/CFGAUDIT2-audit.md', 'scripts/tests/cfgaudit2-report-selftest.ps1', 'docs/cloud-reports/CFGAUDIT2.md')
$extra = @($changed | Where-Object { $_ -and ($allowed -notcontains $_) } | Sort-Object -Unique)
Write-Output ("S6 listing: {0}" -f ((@($changed | Where-Object { $_ } | Sort-Object -Unique)) -join ', '))
Check 'S6 diff lists only the deliverables' ($gitOk -and $extra.Count -eq 0) ("extra: " + ($extra -join ', '))

# --- mutations and hand-made bad samples (must be rejected) ---------------------
$script:tmp = Join-Path ([IO.Path]::GetTempPath()) ("cfgaudit2-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $script:tmp | Out-Null
try {
    Check 'S1 missing report is rejected' (@(Test-Report (Join-Path $script:tmp 'absent.md')) -contains 'S1')

    $good = @('# sample', '', '## Covered files', '- scripts/*.ps1 (10 lines)', '- scripts/hooks/ (1 line)', '- scripts/rz/ and scripts/rz.ps1 (5 lines)',
        '- docs/process/briefs/ (3 lines)', '- .claude/agents/revisore-*.md (4 lines)', '- docs/process/reviewer-routing.json (2 lines)',
        '- docs/process/cloud-prompt.md (2 lines)', '- scripts/cloud-parity-check.ps1 (2 lines)', '- docs/process/cloud-parity.hashes (2 lines)',
        '', '## Findings', '', '| Rank | file:line | problem | exact fix |', '|---|---|---|---|')
    for ($i = 1; $i -le 12; $i++) { $good += ('| {0} | AGENTS.md:1 | LOW sample \| piped | replace X with Y |' -f $i) }
    $good += @('', '## Not checked', '- nothing')
    $gp = Write-Sample 'good.md' $good
    Check 'sample: hand-made valid CRLF sample is accepted' (@(Test-Report $gp).Count -eq 0) (@(Test-Report $gp) -join ',')

    $m = @($good | Where-Object { $_ -ne '## Not checked' })
    Check 'S1 mutation: missing section turns red' (@(Test-Report (Write-Sample 's1.md' $m)) -contains 'S1')

    $m = @($good | Where-Object { $_ -notmatch '^\| 5 \|' })
    Check 'S2 mutation: deleted rank row turns red' (@(Test-Report (Write-Sample 's2a.md' $m)) -contains 'S2')
    $m = @($good | ForEach-Object { $_ -replace '^\| Rank \| file:line \| problem \| exact fix \|$', '| Rank | file:line | problem |' })
    Check 'S2 mutation: 3-column header turns red' (@(Test-Report (Write-Sample 's2b.md' $m)) -contains 'S2')
    $m = @($good | ForEach-Object { $_ -replace '^\| 3 \| (.*) \| LOW ', '| 3 | $1 | minor ' })
    Check 'S2 mutation: missing severity word turns red' (@(Test-Report (Write-Sample 's2c.md' $m)) -contains 'S2')
    $m = @($good | Where-Object { $_ -notmatch '^\| (1[0-2]|[2-9]) \|' })
    Check 'S2 mutation: fewer than 12 rows turns red' (@(Test-Report (Write-Sample 's2d.md' $m)) -contains 'S2')

    $m = @($good | ForEach-Object { $_ -replace '^\| 7 \| AGENTS\.md:1 ', '| 7 | scripts/no-such-file-cfgaudit2.ps1:1 ' })
    Check 'S3 mutation: missing file turns red' (@(Test-Report (Write-Sample 's3a.md' $m)) -contains 'S3')
    $m = @($good | ForEach-Object { $_ -replace '^\| 7 \| AGENTS\.md:1 ', '| 7 | AGENTS.md:999999 ' })
    Check 'S3 mutation: line past end turns red' (@(Test-Report (Write-Sample 's3b.md' $m)) -contains 'S3')
    $m = @($good | ForEach-Object { $_ -replace '^\| 7 \| AGENTS\.md:1 ', '| 7 | ../AGENTS.md:1 ' })
    Check 'S3 mutation: path escaping the repo turns red' (@(Test-Report (Write-Sample 's3c.md' $m)) -contains 'S3')

    $m = @($good | ForEach-Object { $_ -replace '^(\| 4 \| .* \| )replace X with Y \|$', '$1 |' })
    Check 'S4 mutation: blank fix cell turns red' (@(Test-Report (Write-Sample 's4a.md' $m)) -contains 'S4')
    foreach ($w in @('Consider', 'maybe', 'review', 'Investigate')) {
        $m = @($good | ForEach-Object { $_ -replace '^(\| 4 \| .* \| )replace X with Y \|$', ('$1' + $w + ' fixing it |') })
        Check ("S4 mutation: fix starting with '{0}' turns red" -f $w) (@(Test-Report (Write-Sample ("s4-{0}.md" -f $w) $m)) -contains 'S4')
    }

    $m = @($good | Where-Object { $_ -notmatch 'cloud-parity\.hashes' })
    Check 'S5 mutation: missing group turns red' (@(Test-Report (Write-Sample 's5a.md' $m)) -contains 'S5')
    $m = @($good | ForEach-Object { $_ -replace '^- docs/process/briefs/ \(3 lines\)$', '- docs/process/briefs/' })
    Check 'S5 mutation: bullet without line count turns red' (@(Test-Report (Write-Sample 's5b.md' $m)) -contains 'S5')
}
finally {
    Remove-Item -LiteralPath $script:tmp -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:fails -gt 0) { Write-Output ("FAILED {0}" -f $script:fails); exit 1 }
Write-Output 'ALL PASS'
exit 0
