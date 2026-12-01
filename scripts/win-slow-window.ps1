<#
.SYNOPSIS
  Windows Slow window (DEC-036, WINWINDOW1): runs the requested [Trait("Category","Slow")] test classes in one go, only
  when the machine has enough free RAM, and appends the outcome as one JSON line to a log, so an UNVERIFIED Slow class
  gets a recorded result.
.DESCRIPTION
  Builds ONE filter "FullyQualifiedName~A|FullyQualifiedName~B" and calls
  <VerifyScript> -Stage test -NoRestore -Filter <filter> exactly once. It never stops a process.
  -Classes: one or more class names (comma separated under -File); only letters, digits, '.' and '_' (fail closed).
  -FreeMbOverride: fake free RAM in MB, for self-tests only.
  Exit codes: 0 PASS, 1 FAIL, 2 usage/refused input (nothing run), 3 not enough or unreadable free RAM (nothing run).
.EXAMPLE
  powershell -NoProfile -File scripts/win-slow-window.ps1 -Classes "GitWorktreeTests,HostProcessTests"
#>
param(
    [string[]]$Classes,
    [int]$MinFreeMb = 5000,
    [int]$FreeMbOverride = -1,
    [string]$VerifyScript,
    [string]$LogFile
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$utf8 = New-Object System.Text.UTF8Encoding($false)
if (-not $VerifyScript) { $VerifyScript = Join-Path $PSScriptRoot 'verify.ps1' }
if (-not $LogFile) { $LogFile = Join-Path $repo 'artifacts/win-slow-window.log' }

function Write-LogLine([string[]]$names, [string]$result, [string]$lastLine) {
    $entry = [ordered]@{ utc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'); classes = @($names); result = $result; last_line = $lastLine }
    try {
        $dir = Split-Path -Parent ([IO.Path]::GetFullPath($LogFile))
        if (-not (Test-Path -LiteralPath $dir)) { [void](New-Item -ItemType Directory -Path $dir -Force) }
        [IO.File]::AppendAllText([IO.Path]::GetFullPath($LogFile), ((New-Object psobject -Property $entry | ConvertTo-Json -Compress) + "`n"), $utf8)
    }
    catch { Write-Output "WARN log not written ($LogFile): $($_.Exception.Message)" }   # the exit code stays the run's own
}

# Free physical RAM in MB, or -1 when it cannot be read (the caller fails closed).
function Get-FreeMb {
    if ($FreeMbOverride -ge 0) { return [long]$FreeMbOverride }
    try {
        if ($PSVersionTable.PSEdition -eq 'Core' -and -not $IsWindows) {
            $line = @(Get-Content -LiteralPath '/proc/meminfo' -ErrorAction Stop | Where-Object { $_ -match '^MemAvailable:\s+(\d{1,12})\s+kB\s*$' })
            if ($line.Count -ne 1) { return -1 }
            [void]($line[0] -match '(\d{1,12})')
            return [long][math]::Floor([long]$Matches[1] / 1024)
        }
        $kb = [long](Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop).FreePhysicalMemory
        if ($kb -le 0) { return -1 }
        return [long][math]::Floor($kb / 1024)
    }
    catch { return -1 }
}

# Input validation (fail closed: anything unexpected refuses with exit 2 before any run).
$names = @()
foreach ($c in @($Classes)) { foreach ($p in ([string]$c -split ',')) { if ($p.Trim()) { $names += $p.Trim() } } }
if ($names.Count -eq 0) { Write-Output 'REFUSED: -Classes is empty'; exit 2 }
foreach ($n in $names) {
    # Starts with a letter or '_' and holds a letter: '.' or '_' alone would match every test ("FullyQualifiedName~.").
    if ($n.Length -gt 200 -or $n -cnotmatch '^[A-Za-z_][A-Za-z0-9._]*$' -or $n -cnotmatch '[A-Za-z]') { Write-Output 'REFUSED: -Classes allows only letters, digits, dot and underscore, starting with a letter or underscore (max 200 chars each)'; exit 2 }
}
$names = @($names | Select-Object -Unique)
if ($MinFreeMb -le 0) { Write-Output 'REFUSED: -MinFreeMb must be positive'; exit 2 }
if (-not (Test-Path -LiteralPath $VerifyScript -PathType Leaf)) { Write-Output "REFUSED: verify script not found: $VerifyScript"; exit 2 }

$free = Get-FreeMb
if ($free -lt 0) { Write-LogLine $names 'SKIPPED ram_unreadable' ''; Write-Output 'SKIPPED ram_unreadable (nothing run)'; exit 3 }
if ($free -lt $MinFreeMb) { Write-LogLine $names 'SKIPPED low_ram' "free $free MB < $MinFreeMb MB"; Write-Output "SKIPPED low_ram free $free MB < $MinFreeMb MB (nothing run)"; exit 3 }

$filter = (@($names | ForEach-Object { 'FullyQualifiedName~' + $_ })) -join '|'
$exe = @('powershell.exe', 'pwsh.exe', 'pwsh' | ForEach-Object { Join-Path $PSHOME $_ } | Where-Object { Test-Path -LiteralPath $_ })
if ($exe.Count -eq 0) { Write-Output "REFUSED: no PowerShell executable in $PSHOME"; exit 2 }
Write-Output "RUN $($names.Count) Slow class(es), free $free MB"
$prev = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$out = @(& $exe[0] -NoProfile -File $VerifyScript -Stage test -NoRestore -Filter $filter 2>&1 | ForEach-Object { [string]$_ })
$code = $LASTEXITCODE
$ErrorActionPreference = $prev
$out | ForEach-Object { Write-Output $_ }
$nonEmpty = @($out | Where-Object { $_.Trim() })
$last = ''
if ($nonEmpty.Count -gt 0) { $last = $nonEmpty[$nonEmpty.Count - 1].Trim() }
# A filter that matches nothing also exits 0: PASS needs at least one passed test in dotnet's "Passed!/Failed! -" lines.
$passed = 0
foreach ($l in $out) { if ($l -match '^\s*(Passed|Failed)!\s+-.*\bPassed:\s+(\d{1,9})\b') { $passed += [int]$Matches[2] } }
$result = 'FAIL'
if ($code -eq 0 -and $passed -gt 0) { $result = 'PASS' }
if ($code -eq 0 -and $passed -eq 0) { $result = 'FAIL no_tests' }
Write-LogLine $names $result $last
Write-Output "WINDOW $result (verify exit $code)"
if ($result -eq 'PASS') { exit 0 }
exit 1
