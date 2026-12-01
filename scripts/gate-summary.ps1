<#
.SYNOPSIS
  Shrinks a scripts/verify.ps1 log to at most 10 lines (AUTO1-A). No AI: it only parses the log.

.DESCRIPTION
  Prints
    build: ok|FAIL [<first error>]|not run
    tests: Passed!|Failed! Failed: N, Passed: N, Skipped: N   (or `tests: GATE SKIP tree <hash>`, or `NO SUMMARY`)
    FAILED <name> | <first error line> | <file:line>          (at most 5, then `+N more`)
    log: <path>
  plus at most -Top slowest tests, only when the log has duration data (a `SLOWEST` block, or the `Results File:` trx that
  sits in the same directory as the log).
  Exit 0 = Passed! with Failed: 0 (or GATE SKIP) and no build failure | 1 = failed tests or build FAIL |
  2 = log missing/unreadable/oversize, bad argument, or no Passed!/Failed! summary line (a truncated or killed run is
  a FAILED run, never a skipped one).
  The log is only read (streamed, BOM/CRLF/NUL tolerant, capped at 100 MB); nothing is written.

.EXAMPLE
  powershell -NoProfile -File scripts/gate-summary.ps1 -Log $env:TEMP\ryzhuk-verify-20261018-032019.log
#>
param(
    [string]$Log,
    [string]$Top = '10'
)

$ErrorActionPreference = 'Stop'

function Stop-Usage([string]$message) {
    [Console]::Error.WriteLine("gate-summary: $message")
    exit 2
}

if (-not $Log) { Stop-Usage 'usage: gate-summary.ps1 -Log <verify log> [-Top 0..50]' }
if (-not [regex]::IsMatch($Top, '\A[0-9]{1,2}\z') -or [int]$Top -gt 50) { Stop-Usage "bad -Top (0..50): '$Top'" }
$topCount = [int]$Top
if (-not (Test-Path -LiteralPath $Log -PathType Leaf)) { Stop-Usage "cannot read log (missing or not a file): $Log" }
$maxLogBytes = 100MB
$maxLine = 4000     # longer lines are cut before any regex runs
$cap = 240          # printed lines are cut to this length
if ((Get-Item -LiteralPath $Log).Length -gt $maxLogBytes) { Stop-Usage "log is larger than 100 MB: $Log" }

function Clip([string]$s) {
    if ($s.Length -gt $cap) { return $s.Substring(0, $cap - 3) + '...' }
    return $s
}

$summaryRx = [regex]'^\s*(?<k>Passed|Failed)!\s+-\s+Failed:\s*(?<f>\d+),\s*Passed:\s*(?<p>\d+),\s*Skipped:\s*(?<s>\d+),\s*Total:\s*\d+'
$sectionRx = [regex]'^=====\s+(?<n>.+?)\s+\(exit\s+(?<c>-?\d+)\)\s*$'
$testRx = [regex]'^\s+Failed\s+(?<n>\S.*?)(?:\s+\[[^\]]*\])?\s*$'
$headerRx = [regex]'^\s+(?:Failed|Skipped|Passed)\s+\S|^\[xUnit\.net|^(?:Passed|Failed)!|^=====|^Results File:|^Test Run '
$locRx = [regex]'\sin\s+(?<f>.+?:line\s+\d+)\s*$'
$buildErrRx = [regex]'\berror\s+(?:CS|MSB|NU|BC|FS|CA)\d+\b|^\s*Build FAILED'
$skipRx = [regex]'^\s*GATE SKIP:.*?\btree\s+(?<h>[0-9A-Za-z]+)'
$resultsRx = [regex]'^Results File:\s*(?<p>.+?)\s*$'
$slowRx = [regex]'^\s+[0-9][0-9.,]*s\s+\S'

$sumFailed = 0; $sumPassed = 0; $sumSkipped = 0; $summaries = 0; $sawFailedBang = $false
$skipTree = $null
$testExit = $null; $otherExit = $null   # non-zero exit codes of the test section / any section other than build-server shutdown
$section = $null          # name of the current "===== name (exit N)" section
$buildSeen = $false; $buildFailed = $false; $buildError = $null
$failures = New-Object System.Collections.Generic.List[object]
$failureCount = 0
$seenNames = New-Object System.Collections.Generic.HashSet[string]
$current = $null          # failed test being collected
$expectMessage = $false
$resultsFile = $null
$slowest = New-Object System.Collections.Generic.List[string]
$inSlowest = $false

function Close-Test {
    if ($script:current) {
        $script:failureCount++
        if ($script:failures.Count -lt 1000) { $script:failures.Add($script:current) }
        $script:current = $null
    }
    $script:expectMessage = $false
}

$stream = $null
$reader = $null
try {
    $stream = [IO.File]::Open($Log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    $reader = New-Object IO.StreamReader($stream, (New-Object System.Text.UTF8Encoding($false)), $true, 65536)
    while ($null -ne ($raw = $reader.ReadLine())) {
        if ($raw.Length -gt $maxLine) { $raw = $raw.Substring(0, $maxLine) }
        if ($raw.IndexOf([char]0) -ge 0) { $raw = $raw.Replace([string][char]0, '') }
        if ($raw.Length -eq 0) { continue }
        $line = $raw

        if ($inSlowest) {
            if ($slowRx.IsMatch($line)) { if ($slowest.Count -lt 50) { $slowest.Add((Clip $line.TrimEnd())) }; continue }
            $inSlowest = $false
        }
        if ($line.StartsWith('SLOWEST')) { Close-Test; $inSlowest = $true; continue }

        $m = $sectionRx.Match($line)
        if ($m.Success) {
            Close-Test
            $section = $m.Groups['n'].Value
            if ($m.Groups['c'].Value -ne '0') {
                if ($section -eq 'test') { if ($null -eq $testExit) { $testExit = $m.Groups['c'].Value } }
                elseif ($section -ne 'build-server shutdown' -and $section -ne 'restore' -and $section -ne 'build' -and $null -eq $otherExit) { $otherExit = "$section exit $($m.Groups['c'].Value)" }
            }
            if ($section -eq 'restore' -or $section -eq 'build') {
                $buildSeen = $true
                if ($m.Groups['c'].Value -ne '0') { $buildFailed = $true }
            }
            continue
        }

        $m = $summaryRx.Match($line)
        if ($m.Success) {
            Close-Test
            $summaries++
            $sumFailed += [int]$m.Groups['f'].Value; $sumPassed += [int]$m.Groups['p'].Value; $sumSkipped += [int]$m.Groups['s'].Value
            if ($m.Groups['k'].Value -eq 'Failed') { $sawFailedBang = $true }
            continue
        }

        $m = $skipRx.Match($line)
        if ($m.Success -and -not $skipTree) { $skipTree = $m.Groups['h'].Value; continue }

        $m = $resultsRx.Match($line)
        if ($m.Success) { Close-Test; $resultsFile = $m.Groups['p'].Value; continue }

        if ($section -eq $null -or $section -eq 'restore' -or $section -eq 'build') {
            if ($buildErrRx.IsMatch($line)) {
                $buildSeen = $true
                if (-not $buildError -and $line -notmatch 'Build FAILED') { $buildError = Clip $line.Trim() }
                if ($line -match 'Build FAILED' -or $line -match '\berror\s') { $buildFailed = $true }
                continue
            }
        }

        $m = $testRx.Match($line)
        if ($m.Success) {
            Close-Test
            $name = $m.Groups['n'].Value
            if ($seenNames.Add($name)) { $current = [pscustomobject]@{ Name = (Clip $name); Message = $null; Location = $null } }
            continue
        }
        if ($current) {
            if ($headerRx.IsMatch($line)) { Close-Test; continue }
            $trim = $line.Trim()
            if ($trim -eq 'Error Message:') { $expectMessage = $true; continue }
            if ($trim -eq 'Stack Trace:' -or $trim -eq 'Standard Output Messages:') { $expectMessage = $false; continue }
            if ($expectMessage -and -not $current.Message -and $trim) { $current.Message = Clip $trim; $expectMessage = $false; continue }
            if (-not $current.Location) {
                $lm = $locRx.Match($line)
                if ($lm.Success) { $current.Location = Clip $lm.Groups['f'].Value }
            }
        }
    }
    Close-Test
}
catch {
    Stop-Usage "cannot read log: $Log ($($_.Exception.Message))"
}
finally {
    if ($reader) { $reader.Dispose() } elseif ($stream) { $stream.Dispose() }
}

# ---- slowest tests from the trx that sits next to the log (data only; DTDs refused; never a path elsewhere)
if ($topCount -gt 0 -and $slowest.Count -eq 0 -and $resultsFile) {
    try {
        $logDir = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Log))
        $trx = [IO.Path]::GetFullPath($resultsFile)
        if ($trx.EndsWith('.trx', [StringComparison]::OrdinalIgnoreCase) -and ([IO.Path]::GetDirectoryName($trx) -eq $logDir) -and (Test-Path -LiteralPath $trx -PathType Leaf) -and (Get-Item -LiteralPath $trx).Length -le 100MB) {
            $settings = New-Object System.Xml.XmlReaderSettings
            $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
            $settings.XmlResolver = $null
            $xr = [System.Xml.XmlReader]::Create($trx, $settings)
            $rows = New-Object System.Collections.Generic.List[object]
            try {
                while ($xr.Read()) {
                    if ($xr.NodeType -eq [System.Xml.XmlNodeType]::Element -and $xr.LocalName -eq 'UnitTestResult') {
                        $d = $xr.GetAttribute('duration'); $n = $xr.GetAttribute('testName')
                        $ts = [TimeSpan]::Zero
                        if ($d -and $n -and [TimeSpan]::TryParse($d, [Globalization.CultureInfo]::InvariantCulture, [ref]$ts)) { $rows.Add([pscustomobject]@{ S = $ts.TotalSeconds; N = $n }) }
                    }
                }
            }
            finally { $xr.Dispose() }
            foreach ($row in ($rows | Sort-Object S -Descending | Select-Object -First $topCount)) {
                $n = $row.N -replace '^Ryzhuk\.Assistant\.Tests\.', ''
                $slowest.Add((Clip ([string]::Format([Globalization.CultureInfo]::InvariantCulture, '  {0,7:N1}s {1}', $row.S, $n))))
            }
        }
    }
    catch { }   # slowest tests are optional; a bad trx never changes the verdict
}

# ---- verdict
$lines = New-Object System.Collections.Generic.List[string]
$exit = 0
if ($buildFailed) { $lines.Add($(if ($buildError) { "build: FAIL $buildError" } else { 'build: FAIL' })); $exit = 1 }
elseif ($buildSeen) { $lines.Add('build: ok') }
else { $lines.Add('build: not run') }

if ($summaries -gt 0) {
    $word = if ($sawFailedBang -or $sumFailed -gt 0) { 'Failed!' } else { 'Passed!' }
    $lines.Add("tests: $word Failed: $sumFailed, Passed: $sumPassed, Skipped: $sumSkipped")
    if ($word -eq 'Failed!') { $exit = 1 }
    if ($null -ne $testExit) { $lines.Add("tests: FAIL (test exit $testExit)"); $exit = 1 }
    elseif ($null -ne $otherExit) { $lines.Add("tests: FAIL ($otherExit)"); $exit = 1 }
}
elseif ($skipTree -and -not $buildFailed) { $lines.Add("tests: GATE SKIP tree $skipTree") }
elseif ($buildFailed) { $lines.Add('tests: NO SUMMARY (build failed first)') }
else { $lines.Add('NO SUMMARY'); $exit = 2 }

$shown = 0
foreach ($f in $failures) {
    if ($shown -ge 5) { break }
    $text = "FAILED $($f.Name)"
    if ($f.Message) { $text += " | $($f.Message)" }
    if ($f.Location) { $text += $(if ($f.Message) { " | $($f.Location)" } else { " | | $($f.Location)" }) }
    $lines.Add((Clip $text))
    $shown++
}
if ($failureCount -gt 5) { $lines.Add("+$($failureCount - 5) more") }
$lines.Add("log: $Log")
foreach ($l in $lines) { Write-Output $l }
if ($topCount -gt 0) { $slowest | Select-Object -First $topCount | ForEach-Object { Write-Output $_ } }
exit $exit
