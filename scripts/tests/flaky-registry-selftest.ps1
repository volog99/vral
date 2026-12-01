<#
.SYNOPSIS
  Self-test of the FLAKY.txt registry format and expiry (STAB1). Extracts Read-FlakyRegistry and its helpers from
  scripts/verify.ps1 by AST and runs them against temp files under %TEMP% only; never runs the real test suite.
  Cases: format, missing-expiry, invalid-date, expired, real-registry. Prints PASS/FAIL per case, then SELFTEST PASS (exit 0)
  or `FAIL <case>: <reason>` lines (exit 1).
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$repoRoot = Split-Path $scripts -Parent
$verifyPath = Join-Path $scripts 'verify.ps1'
$realRegistry = Join-Path $repoRoot 'docs/process/FLAKY.txt'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-flaky-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:failLines = New-Object System.Collections.Generic.List[string]

function Check([string]$case, [bool]$ok, [string]$reason = '') {
    Write-Output ("{0} {1}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $case)
    if (-not $ok) { $script:failLines.Add("FAIL ${case}: $reason") }
}

# ---- parse verify.ps1 (never run it) and pick what the reader needs
$tokens = $null; $errs = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($verifyPath, [ref]$tokens, [ref]$errs)
if ($errs -and $errs.Count -gt 0) { Write-Output "FAIL parse: verify.ps1 does not parse: $($errs[0].Message)"; exit 1 }
$funcNames = @('Write-FlakyLog', 'Test-FlakyReparse', 'ConvertFrom-FlakyLine', 'Read-FlakyRegistry')
$funcs = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $funcNames -contains $n.Name }, $true))
function Get-VerifyAssignment([string]$var) {
    $a = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq "`$$var" }, $true))
    if ($a.Count -ne 1) { return $null }
    return $a[0]
}
$neverAssign = Get-VerifyAssignment 'flakyNeverRetry'
if (-not $neverAssign) { Write-Output 'FAIL parse: $flakyNeverRetry assignment not found exactly once in verify.ps1'; exit 1 }
$neverRegex = [string]$neverAssign.Right.Expression.Value

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    # Load the reader into this scope with its settings; $root/$flakyFile/$log point at the throwaway dir.
    foreach ($v in @('flakyMaxBytes', 'flakyMaxEntries', 'flakyMaxName', 'flakyNameRegex')) {
        $as = Get-VerifyAssignment $v
        if (-not $as) { throw "assignment `$$v not found in verify.ps1" }
        Invoke-Expression $as.Extent.Text
    }
    $flakyNeverRetry = $neverRegex
    foreach ($f in $funcs) { Invoke-Expression $f.Extent.Text }
    if (-not (Get-Command Read-FlakyRegistry -ErrorAction SilentlyContinue)) { throw 'Read-FlakyRegistry not extracted' }

    $root = $tmp
    $log = Join-Path $tmp 'gate.log'
    $flakyFile = Join-Path $tmp 'FLAKY.txt'
    $name = 'Ryzhuk.Assistant.Tests.Widgets.WidgetTimerTests.Ticks_once'
    $today = (Get-Date).ToUniversalTime().Date

    function Read-Fixture([string[]]$lines) {
        [IO.File]::WriteAllText($flakyFile, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding($false)))
        if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force }
        $host6 = & { Read-FlakyRegistry 6>&1 }
        $console = @($host6 | Where-Object { $_ -is [System.Management.Automation.InformationRecord] } | ForEach-Object { "$($_.MessageData)" })
        $raw = @($host6 | Where-Object { $null -eq $_ -or $_ -isnot [System.Management.Automation.InformationRecord] })
        # fail closed = the reader returned $null (one $null item); an empty registry emits nothing, entries are the emitted names
        $failed = ($raw.Count -eq 1 -and $null -eq $raw[0])
        $entries = @(if ($failed) { @() } else { $raw | ForEach-Object { $_ } })
        $logText = if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Raw } else { '' }
        return [pscustomobject]@{ Failed = $failed; Entries = $entries; Console = $console; Log = $logText }
    }

    # ---- format: `<name> # expires: YYYY-MM-DD` is read; the header comment of the real file says so
    $future = $today.AddDays(30).ToString('yyyy-MM-dd')
    $r = Read-Fixture @('# comment', "$name # expires: $future")
    Check 'format' (@($r.Entries).Count -eq 1 -and $r.Entries[0] -ceq $name) "entries=$(@($r.Entries) -join ',') log=$($r.Log)"
    $header = (Get-Content -LiteralPath $realRegistry -Encoding UTF8 | Where-Object { $_.StartsWith('#') }) -join "`n"
    Check 'format header documents the suffix' ($header -match '# expires: YYYY-MM-DD') 'the FLAKY.txt header does not mention `# expires: YYYY-MM-DD`'

    # ---- missing-expiry / invalid dates: fail closed (null registry), reason in the log
    foreach ($bad in @(
            @('missing-expiry', $name),
            @('missing-expiry bare comment marker', "$name #"),
            @('invalid-date calendar', "$name # expires: 2026-13-45"),
            @('invalid-date shape', "$name # expires: 27-12-2026"),
            @('invalid-date two spaces', "$name  # expires: $future"),
            @('invalid-date trailing text', "$name # expires: $future x"))) {
        $r = Read-Fixture @("$name # expires: $future", $bad[1])
        Check $bad[0] ($r.Failed -and $r.Log -match 'invalid line') "entries=$(@($r.Entries) -join ',') log=$($r.Log)"
    }

    # ---- expired: dropped, FLAKY-INFO expired in the log, FLAKY EXPIRED on the console, other entries kept
    $other = 'Ryzhuk.Assistant.Tests.Widgets.WidgetOtherTests.Ticks_twice'
    $yesterday = $today.AddDays(-1).ToString('yyyy-MM-dd')
    $r = Read-Fixture @("$name # expires: $yesterday", "$other # expires: $($today.ToString('yyyy-MM-dd'))")
    Check 'expired dropped, today kept' (@($r.Entries).Count -eq 1 -and $r.Entries[0] -ceq $other) "entries=$(@($r.Entries) -join ',')"
    Check 'expired log line' ($r.Log -match "(?m)^FLAKY-INFO expired .*$([regex]::Escape($name))") $r.Log
    Check 'expired console line' (@($r.Console | Where-Object { $_ -ceq "FLAKY EXPIRED $name" }).Count -eq 1) "console=$($r.Console -join '|')"
    $r = Read-Fixture @("$name # expires: $yesterday")
    Check 'expired only entry: empty registry, not null' (-not $r.Failed -and @($r.Entries).Count -eq 0 -and $r.Log -match 'expired') $r.Log

    # ---- real-registry: the committed FLAKY.txt
    $realOk = $true
    $lines = @(Get-Content -LiteralPath $realRegistry -Encoding UTF8 | Where-Object { $_ -ne '' -and -not $_.StartsWith('#') })
    $limit = $today.AddDays(90)
    foreach ($l in $lines) {
        if ($l -cnotmatch '^(\S+) # expires: (\d{4}-\d{2}-\d{2})$') { Check 'real-registry format' $false "bad line: $l"; $realOk = $false; continue }
        $n = $Matches[1]; $d = $Matches[2]
        if ($n -match $neverRegex) { Check 'real-registry never-retry' $false "entry can never be retried (matches flakyNeverRetry): $n"; $realOk = $false }
        $dt = [datetime]::MinValue
        if (-not [datetime]::TryParseExact($d, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$dt)) {
            Check 'real-registry date' $false "invalid date in: $l"; $realOk = $false
        }
        elseif ($dt.Date -gt $limit) { Check 'real-registry horizon' $false "expiry more than 90 days ahead: $l"; $realOk = $false }
    }
    # the real file must also be accepted by verify.ps1's own reader: decided from what the reader returned ($null = FAIL, any reason)
    if (Test-FlakyReparse $realRegistry) { Check 'real-registry reader' $false "the real registry is a reparse point: $realRegistry"; $realOk = $false }
    else {
        Copy-Item -LiteralPath $realRegistry -Destination $flakyFile -Force
        if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force }
        $host6 = & { Read-FlakyRegistry 6>&1 }
        $raw = @($host6 | Where-Object { $null -eq $_ -or $_ -isnot [System.Management.Automation.InformationRecord] })
        if ($raw.Count -eq 1 -and $null -eq $raw[0]) {
            $realLog = if (Test-Path -LiteralPath $log) { (Get-Content -LiteralPath $log -Raw).Trim() } else { '' }
            Check 'real-registry reader' $false "verify.ps1 reader returned null for the real registry: $realLog"; $realOk = $false
        }
    }
    Check 'real-registry' $realOk 'see the lines above'
}
catch { $script:failLines.Add("FAIL harness: $($_.Exception.Message)") }
finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue } }

if ($script:failLines.Count -gt 0) { $script:failLines | ForEach-Object { Write-Output $_ }; exit 1 }
Write-Output 'SELFTEST PASS'
exit 0
