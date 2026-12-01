<#
.SYNOPSIS
  Diff coverage gate (F2): the share of ADDED, coverable src/ lines (against -Base) that a cobertura report shows as hit,
  compared with the ratcheted threshold in scripts/coverage-threshold.txt.

.DESCRIPTION
  Input is the cobertura.xml of a coverlet run (verify.ps1 -Stage fast -Coverage produces it). Added lines come from
  `git diff -U0 <merge-base of -Base and HEAD>` (committed + working tree) plus untracked src files (all lines added).
  A line counts when the report lists it as coverable (hits >= 0); a file missing from the report counts as uncovered, with
  its non-blank, non-comment added lines as the estimate (fail-closed: unknown is not covered). The Tray WinExe UI shell is
  excluded: it is not referenced by any test project and is exercised by scripts/smoke-panel.ps1.

  The threshold file holds one number (percent). It is a RATCHET: the value may only grow. If it is lower than the version at
  -Base the gate fails, whatever the coverage. Prints "DIFF COVERAGE x% (covered/total added lines), threshold y%: PASS|FAIL"
  and up to 10 uncovered file:line; exit 0 = pass, 1 = fail or unusable input.
#>
param(
    [Parameter(Mandatory)][string]$Cobertura,
    [string]$Repo = (Split-Path $PSScriptRoot -Parent),
    [string]$Base = 'main',
    [string]$ThresholdFile = 'scripts/coverage-threshold.txt'
)

$ErrorActionPreference = 'Stop'
$excluded = '^src/Ryzhuk\.Assistant\.Tray/'

function Fail([string]$message) { Write-Output "DIFF COVERAGE FAIL: $message"; exit 1 }

function Invoke-GitCmd([string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = @(& git -C $Repo @arguments 2>$null | ForEach-Object { "$_" })
        return [pscustomobject]@{ Code = $LASTEXITCODE; Lines = $out }
    }
    finally { $ErrorActionPreference = $previous }
}

if (-not (Test-Path -LiteralPath $Cobertura -PathType Leaf)) { Fail "coverage report not found: $Cobertura" }
try {
    $xml = New-Object System.Xml.XmlDocument
    $xml.XmlResolver = $null   # no DTD/entity resolution on a file we did not write
    $xml.Load($Cobertura)
}
catch { Fail "coverage report is not valid XML: $($_.Exception.Message)" }

# Threshold: a number, never lower than the one at -Base.
$thresholdPath = Join-Path $Repo $ThresholdFile
if (-not (Test-Path -LiteralPath $thresholdPath -PathType Leaf)) { Fail "threshold file missing: $ThresholdFile" }
$threshold = 0.0
if (-not [double]::TryParse((Get-Content -LiteralPath $thresholdPath -TotalCount 1).Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$threshold) -or $threshold -lt 0 -or $threshold -gt 100) {
    Fail "threshold file does not hold a percentage (0-100): $ThresholdFile"
}

$mergeBase = Invoke-GitCmd @('merge-base', $Base, 'HEAD')
if ($mergeBase.Code -ne 0 -or $mergeBase.Lines.Count -eq 0) { Fail "cannot find the merge base with '$Base'" }
$baseSha = $mergeBase.Lines[0].Trim()
$baseThreshold = Invoke-GitCmd @('show', "${baseSha}:$ThresholdFile")
if ($baseThreshold.Code -eq 0 -and $baseThreshold.Lines.Count -gt 0) {
    $baseValue = 0.0
    if ([double]::TryParse($baseThreshold.Lines[0].Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$baseValue) -and $threshold -lt $baseValue) {
        Fail "threshold lowered from $baseValue to $threshold (the ratchet only goes up)"
    }
}

# Coverable lines per repo-relative file from the report: union over every <class> of the file, max hits.
$covered = @{}
$rootFull = (Resolve-Path -LiteralPath $Repo).Path.Replace('\', '/').TrimEnd('/') + '/'
foreach ($class in $xml.SelectNodes('//class')) {
    $file = "$($class.GetAttribute('filename'))".Replace('\', '/')
    if (-not $file) { continue }
    if ($file.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) { $file = $file.Substring($rootFull.Length) }
    $file = $file.TrimStart('/')
    if (-not $covered.ContainsKey($file)) { $covered[$file] = @{} }
    foreach ($line in $class.SelectNodes('lines/line')) {
        $n = [int]$line.GetAttribute('number')
        $hits = [int]$line.GetAttribute('hits')
        if (-not $covered[$file].ContainsKey($n) -or $covered[$file][$n] -lt $hits) { $covered[$file][$n] = $hits }
    }
}
$coveredByLower = @{}
foreach ($k in $covered.Keys) { $coveredByLower[$k.ToLowerInvariant()] = $covered[$k] }

# Added lines per src .cs file.
$added = @{}
$diff = Invoke-GitCmd @('diff', '-U0', '--no-color', '--no-ext-diff', $baseSha, '--', 'src')
if ($diff.Code -ne 0) { Fail 'git diff failed' }
$current = $null
foreach ($l in $diff.Lines) {
    if ($l -match '^\+\+\+ b/(.+)$') { $current = $Matches[1]; continue }
    if ($l -match '^\+\+\+ /dev/null') { $current = $null; continue }
    if ($current -and $l -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@') {
        $start = [int]$Matches[1]
        $count = if ($Matches[2] -ne '' -and $null -ne $Matches[2]) { [int]$Matches[2] } else { 1 }
        if ($count -gt 0 -and $current -like '*.cs') {
            if (-not $added.ContainsKey($current)) { $added[$current] = [System.Collections.Generic.List[int]]::new() }
            foreach ($n in $start..($start + $count - 1)) { $added[$current].Add($n) }
        }
    }
}
$untracked = Invoke-GitCmd @('ls-files', '--others', '--exclude-standard', '--', 'src')
foreach ($f in $untracked.Lines) {
    if ($f -like '*.cs') {
        $count = @([IO.File]::ReadAllLines((Join-Path $Repo $f))).Count
        $added[$f] = [System.Collections.Generic.List[int]]::new([int[]]@(if ($count -gt 0) { 1..$count } else { @() }))
    }
}

$total = 0
$hit = 0
$uncovered = [System.Collections.Generic.List[string]]::new()
foreach ($file in ($added.Keys | Sort-Object)) {
    if ($file -match $excluded) { continue }
    $lines = $coveredByLower[$file.ToLowerInvariant()]
    if ($null -ne $lines) {
        foreach ($n in $added[$file]) {
            if ($lines.ContainsKey($n)) {
                $total++
                if ($lines[$n] -gt 0) { $hit++ } else { $uncovered.Add("${file}:$n") }
            }
        }
    }
    else {
        # Not in the report at all: never loaded by a test. Estimate its coverable lines and count them uncovered.
        $text = @([IO.File]::ReadAllLines((Join-Path $Repo $file)))
        foreach ($n in $added[$file]) {
            if ($n -le $text.Count) {
                $t = $text[$n - 1].Trim()
                if ($t -and $t -ne '{' -and $t -ne '}' -and -not $t.StartsWith('//') -and -not $t.StartsWith('using ') -and -not $t.StartsWith('namespace ')) {
                    $total++
                    $uncovered.Add("${file}:$n")
                }
            }
        }
    }
}

if ($total -eq 0) {
    Write-Output "DIFF COVERAGE n/a: no added coverable src lines vs $Base, threshold $threshold%: PASS"
    exit 0
}
$percent = 100.0 * $hit / $total
$text = [string]::Format([Globalization.CultureInfo]::InvariantCulture, 'DIFF COVERAGE {0:0.0}% ({1}/{2} added lines), threshold {3:0.#}%', $percent, $hit, $total, $threshold)
if ($percent + 1e-9 -ge $threshold) { Write-Output "$text`: PASS"; exit 0 }
Write-Output "$text`: FAIL"
Write-Output ('uncovered: ' + (($uncovered | Select-Object -First 10) -join ', ') + $(if ($uncovered.Count -gt 10) { " ... +$($uncovered.Count - 10)" } else { '' }))
exit 1
