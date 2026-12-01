<#
.SYNOPSIS
  Self-test of CFGAUDIT1: checks the shape of the Claude Code configuration audit report
  (docs/cloud-reports/CFGAUDIT1-audit.md) and that the branch diff holds only the deliverables.
  S1 sections, S2 findings table and ranks, S3 file:line cells resolve at the base, S4 exact fix cells,
  S5 covered groups, S6 diff listing. The checks parse any report of this shape; a self-check runs them
  on hand-made bad samples in a throwaway dir under %TEMP% and each one must be rejected by its case.
  Prints PASS/FAIL per case, ALL PASS at the end; exit 0 ok, 1 a check failed, 2 usage/unreadable input.
#>
param(
    [string]$Report = 'docs/cloud-reports/CFGAUDIT1-audit.md',
    [string]$Base = 'origin/main',
    [string]$Allowed = 'docs/cloud-reports/CFGAUDIT1-audit.md,scripts/tests/cfgaudit1-report-selftest.ps1,docs/cloud-reports/CFGAUDIT1.md'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$Groups = @('CLAUDE.md', 'AGENTS.md', '.claude/settings', '.claude/hooks', '.claude/rules', '.claude/agents', '.claude/skills')
$Header = @('Rank', 'file:line', 'problem', 'exact fix')

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Line count of <rel> in git tree <ref> of <root>; -1 when the path is missing there.
function Get-GitLineCount([string]$root, [string]$ref, [string]$rel) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $text = @(& git -C $root show ("{0}:{1}" -f $ref, $rel) 2>$null)
        if ($LASTEXITCODE -ne 0) { return -1 }
        return $text.Count
    }
    finally { $ErrorActionPreference = $p }
}

# Line count of <rel> under the directory <root>; -1 when missing or outside the root.
function Get-FsLineCount([string]$root, [string]$rel) {
    $full = [IO.Path]::GetFullPath((Join-Path $root $rel))
    $rootFull = [IO.Path]::GetFullPath($root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $full.StartsWith($rootFull)) { return -1 }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { return -1 }
    return @([IO.File]::ReadAllLines($full, $utf8)).Count
}

# Splits a markdown table row on pipes that are not escaped as \|.
function Split-Row([string]$line) {
    $t = $line.Trim()
    if ($t.StartsWith('|')) { $t = $t.Substring(1) }
    if ($t.EndsWith('|') -and -not $t.EndsWith('\|')) { $t = $t.Substring(0, $t.Length - 1) }
    return @([regex]::Split($t, '(?<!\\)\|') | ForEach-Object { $_.Trim() })
}

# Returns @{ S1 = errors; S2 = ...; S3 = ...; S4 = ...; S5 = ... } for the report text.
# $lineCount: scriptblock (rel path) -> line count or -1.
function Test-ReportShape([string[]]$lines, [scriptblock]$lineCount) {
    $err = @{ S1 = @(); S2 = @(); S3 = @(); S4 = @(); S5 = @() }
    $sections = @{}
    $current = $null
    foreach ($l in $lines) {
        if ($l -match '^##\s+(.+?)\s*$') { $current = $Matches[1]; $sections[$current] = New-Object System.Collections.ArrayList; continue }
        if ($null -ne $current) { [void]$sections[$current].Add($l) }
    }
    foreach ($s in @('Covered files', 'Findings', 'Not checked')) {
        if (-not $sections.ContainsKey($s)) { $err.S1 += "missing section '## $s'" }
        elseif (@($sections[$s] | Where-Object { $_.Trim() }).Count -eq 0) { $err.S1 += "empty section '## $s'" }
    }

    $rows = @()
    if ($sections.ContainsKey('Findings')) {
        $table = @($sections['Findings'] | Where-Object { $_.Trim().StartsWith('|') })
        if ($table.Count -lt 2) { $err.S2 += 'no findings table' }
        else {
            $head = Split-Row $table[0]
            if (($head -join '|') -ne ($Header -join '|')) { $err.S2 += "header is '$($head -join ' | ')'" }
            if ($table[1] -notmatch '^\s*\|(\s*:?-{3,}:?\s*\|){4}\s*$') { $err.S2 += 'second line is not the 4-column separator' }
            $rows = @($table | Select-Object -Skip 2)
        }
    }
    else { $err.S2 += 'no Findings section' }
    if ($rows.Count -lt 12) { $err.S2 += "only $($rows.Count) data rows (need 12)" }
    $expected = 1
    foreach ($r in $rows) {
        $c = Split-Row $r
        if ($c.Count -ne 4) { $err.S2 += "row with $($c.Count) cells: $r"; $expected++; continue }
        if ($c[0] -ne [string]$expected) { $err.S2 += "rank '$($c[0])' where $expected was expected" }
        if ($c[2] -cnotmatch '^(HIGH|MED|LOW)\b') { $err.S2 += "rank $($c[0]): problem does not start with HIGH, MED or LOW" }
        $ref = $c[1].Trim('`', ' ')
        if ($ref -notmatch '^(.+?):(\d+)(?:-(\d+))?$') { $err.S3 += "rank $($c[0]): '$($c[1])' is not file:line" }
        else {
            $rel = $Matches[1]; $from = [int]$Matches[2]; $to = $from
            if ($Matches[3]) { $to = [int]$Matches[3] }
            $n = & $lineCount $rel
            if ($n -lt 0) { $err.S3 += "rank $($c[0]): $rel does not exist" }
            elseif ($from -lt 1 -or $to -lt $from -or $to -gt $n) { $err.S3 += "rank $($c[0]): line $from-$to outside 1..$n of $rel" }
        }
        $fix = $c[3].Trim('`', ' ', '"')
        if (-not $fix) { $err.S4 += "rank $($c[0]): empty exact fix" }
        elseif ($fix -match '^(?i)(consider|maybe|review|investigate)\b') { $err.S4 += "rank $($c[0]): fix starts with '$($Matches[1])'" }
        $expected++
    }

    if ($sections.ContainsKey('Covered files')) {
        $bullets = @($sections['Covered files'] | Where-Object { $_ -match '^\s*[-*]\s+' })
        if ($bullets.Count -eq 0) { $err.S5 += 'no bullets in Covered files' }
        foreach ($b in $bullets) { if ($b -notmatch '\b\d+\s+lines?\b') { $err.S5 += "bullet without a line count: $b" } }
        foreach ($g in $Groups) {
            if (@($bullets | Where-Object { $_.Contains($g) }).Count -eq 0) { $err.S5 += "group '$g' not covered" }
        }
    }
    else { $err.S5 += 'no Covered files section' }
    return $err
}

# ---- real report ----
$reportFull = Join-Path $repo $Report
Check 'S1 report exists' (Test-Path -LiteralPath $reportFull -PathType Leaf) $Report
if (Test-Path -LiteralPath $reportFull -PathType Leaf) {
    $lines = [IO.File]::ReadAllLines($reportFull, $utf8)
    $baseOk = (Get-GitLineCount $repo $Base 'AGENTS.md') -ge 0
    if (-not $baseOk) { Write-Output "unreadable base ref $Base"; exit 2 }
    $counter = { param($rel) Get-GitLineCount $repo $Base $rel }
    $r = Test-ReportShape $lines $counter
    Check 'S1 sections Covered files, Findings, Not checked' ($r.S1.Count -eq 0) ($r.S1 -join '; ')
    Check 'S2 findings table: header, >= 12 rows, ranks 1..N, severity word' ($r.S2.Count -eq 0) ($r.S2 -join '; ')
    Check "S3 every file:line resolves at $Base" ($r.S3.Count -eq 0) ($r.S3 -join '; ')
    Check 'S4 every exact fix is concrete' ($r.S4.Count -eq 0) ($r.S4 -join '; ')
    Check 'S5 every File group is covered with a line count' ($r.S5.Count -eq 0) ($r.S5 -join '; ')
}
else {
    foreach ($s in @('S2', 'S3', 'S4', 'S5')) { Check "$s (no report)" $false 'report missing' }
}

# ---- S6: diff listing ----
$p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
$names = @(& git -C $repo diff --name-only $Base 2>$null | Where-Object { $_ })
$untracked = @(& git -C $repo ls-files --others --exclude-standard 2>$null | Where-Object { $_ })
$ErrorActionPreference = $p
$allowedList = @($Allowed.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$extra = @(@($names) + @($untracked) | Sort-Object -Unique | Where-Object { $allowedList -notcontains $_ })
Write-Output ("S6 listing: {0}" -f ((@($names) + @($untracked) | Sort-Object -Unique) -join ', '))
Check "S6 diff against $Base holds only the deliverables" ($extra.Count -eq 0) ("unexpected: " + ($extra -join ', '))

# ---- self-check: the checks reject hand-made bad samples (no hardcoding to this report) ----
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-cfgaudit1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    New-Item -ItemType Directory -Path (Join-Path $tmp 'cfg') -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $tmp 'cfg/a.txt'), "one`ntwo`nthree`n", $utf8)
    $fsCounter = { param($rel) Get-FsLineCount $tmp $rel }
    $good = New-Object System.Collections.ArrayList
    [void]$good.Add('# sample'); [void]$good.Add('## Covered files')
    foreach ($g in $Groups) { [void]$good.Add("- ``$g`` (7 lines)") }
    [void]$good.Add('## Findings'); [void]$good.Add('| Rank | file:line | problem | exact fix |'); [void]$good.Add('|---|---|---|---|')
    for ($i = 1; $i -le 12; $i++) { [void]$good.Add("| $i | ``cfg/a.txt:$(1 + ($i % 3))`` | LOW sample \| pipe | Replace x with y |") }
    [void]$good.Add('## Not checked'); [void]$good.Add('- nothing')
    $g0 = Test-ReportShape ([string[]]$good) $fsCounter
    $allClean = ($g0.S1.Count + $g0.S2.Count + $g0.S3.Count + $g0.S4.Count + $g0.S5.Count) -eq 0
    Check 'self-check: a well-formed sample passes every case' $allClean (($g0.Values | ForEach-Object { $_ }) -join '; ')

    $firstRow = $good.IndexOf('| 1 | `cfg/a.txt:2` | LOW sample \| pipe | Replace x with y |')
    $cases = @(
        @{ Case = 'S1'; Name = 'no Not checked section'; Edit = { param($l) @($l | Where-Object { $_ -ne '## Not checked' -and $_ -ne '- nothing' }) } },
        @{ Case = 'S2'; Name = 'one rank row deleted'; Edit = { param($l) $c = [System.Collections.ArrayList]@($l); $c.RemoveAt($firstRow + 4); @($c) } },
        @{ Case = 'S2'; Name = 'wrong header'; Edit = { param($l) @($l | ForEach-Object { if ($_ -eq '| Rank | file:line | problem | exact fix |') { '| Rank | where | problem | fix |' } else { $_ } }) } },
        @{ Case = 'S2'; Name = 'no severity word'; Edit = { param($l) @($l | ForEach-Object { $_ -replace '\| LOW sample', '| sample' }) } },
        @{ Case = 'S3'; Name = 'cell points to a missing file'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `cfg/missing.txt:1` | LOW x | Replace x |'; $c } },
        @{ Case = 'S3'; Name = 'line beyond the file'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `cfg/a.txt:9` | LOW x | Replace x |'; $c } },
        @{ Case = 'S3'; Name = 'path escaping the root'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `../outside.txt:1` | LOW x | Replace x |'; $c } },
        @{ Case = 'S4'; Name = 'blank exact fix'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `cfg/a.txt:1` | LOW x |  |'; $c } },
        @{ Case = 'S4'; Name = 'fix starting with consider'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `cfg/a.txt:1` | LOW x | Consider replacing x |'; $c } },
        @{ Case = 'S4'; Name = 'fix starting with investigate'; Edit = { param($l) $c = @($l); $c[$firstRow] = '| 1 | `cfg/a.txt:1` | LOW x | investigate later |'; $c } },
        @{ Case = 'S5'; Name = 'skills group missing'; Edit = { param($l) @($l | Where-Object { -not $_.Contains('.claude/skills') }) } },
        @{ Case = 'S5'; Name = 'bullet without line count'; Edit = { param($l) @($l | ForEach-Object { if ($_.Contains('AGENTS.md')) { '- `AGENTS.md`' } else { $_ } }) } }
    )
    foreach ($k in $cases) {
        $bad = [string[]](& $k.Edit ([string[]]$good))
        $res = Test-ReportShape $bad $fsCounter
        Check ("self-check {0} rejects: {1}" -f $k.Case, $k.Name) ($res[$k.Case].Count -gt 0) 'accepted a bad sample'
    }
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}

if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output ("{0} FAIL" -f $script:fails)
exit 1
