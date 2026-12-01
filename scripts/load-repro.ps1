<#
.SYNOPSIS
  Reproduce a flaky test under CPU load (zero AI): start N CPU burners, run the filtered test stage for C cycles, stop only the burners it started.
.DESCRIPTION
  Each cycle runs `scripts/verify.ps1 -Stage test -NoRestore -Filter <Filter>` (or the file given with -Runner, called with the same
  arguments) and prints `LOAD-REPRO cycle i/C PASS|FAIL`; a failing cycle also prints the last lines of its output. Build first
  (`verify.ps1 -Stage build`). Burners are hidden powershell processes that end by themselves after -MaxMinutes, and the script kills in
  `finally` only the Process handles it started (HasExited checked; handles held open so a pid cannot be reused) (never anything else). Final line:
  `LOAD-REPRO pass P fail F of C (burners B)`. Use it for the "N consecutive runs under the same load" evidence of a flake task.
  Exit 0 = every cycle passed, 1 = at least one failed, 2 = usage error (bad filter/cycles/burners/runner).
.EXAMPLE
  powershell -NoProfile -File scripts/load-repro.ps1 -Filter "FullyQualifiedName~PeerIdentityStoreTests" -Cycles 20
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Filter,
    [int]$Cycles = 20,
    [int]$Burners = -1,
    [int]$MaxMinutes = 60,
    [string]$Runner = '',
    [switch]$StopOnFail
)
$ErrorActionPreference = 'Stop'
function Fail2([string]$m) { [Console]::Error.WriteLine("load-repro: $m"); exit 2 }

if ($Filter -notmatch '^[A-Za-z0-9_.~=|&!() ]{1,300}$') { Fail2 'Filter may contain only letters, digits and _ . ~ = | & ! ( ) space' }
if ($Cycles -lt 1 -or $Cycles -gt 500) { Fail2 'Cycles must be 1..500' }
if ($MaxMinutes -lt 1 -or $MaxMinutes -gt 240) { Fail2 'MaxMinutes must be 1..240' }
if ($Burners -lt 0) { $Burners = [Environment]::ProcessorCount }
if ($Burners -gt 64) { Fail2 'Burners must be 0..64' }
if (-not $Runner) { $Runner = Join-Path $PSScriptRoot 'verify.ps1' }
if (-not (Test-Path -LiteralPath $Runner -PathType Leaf)) { Fail2 "runner not found: $Runner" }

$ps = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
$onWindows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT  # exact on 5.1 and 7 ($IsWindows is missing in 5.1)
$burnOut = New-Object System.Collections.Generic.List[string]  # off Windows: burner stdout/stderr files, deleted in finally
$started = New-Object System.Collections.Generic.List[object]  # Process objects: an open handle keeps the pid from being reused
$pass = 0; $fail = 0; $done = 0
try {
    $burn = '$e=(Get-Date).AddMinutes(' + $MaxMinutes + '); while((Get-Date) -lt $e){ $x=1; for($i=0;$i -lt 200000;$i++){ $x=$x*3+$i } }'
    for ($b = 0; $b -lt $Burners; $b++) {
        # -WindowStyle exists only on Windows (on Linux/macOS Start-Process refuses it): hide the burner window there only
        $sp = @{ FilePath = $ps; ArgumentList = @('-NoProfile', '-Command', $burn); PassThru = $true }
        if ($onWindows) { $sp['WindowStyle'] = 'Hidden' }
        else {
            # Off Windows a burner would inherit our stdout: a caller reading it to the end would wait for every burner
            # (a surviving one hides itself behind the wait). Give each burner its own files instead.
            $o = [IO.Path]::GetTempFileName(); $e = [IO.Path]::GetTempFileName(); $burnOut.Add($o); $burnOut.Add($e)
            $sp['RedirectStandardOutput'] = $o; $sp['RedirectStandardError'] = $e
        }
        $p = Start-Process @sp
        $started.Add($p)
    }
    for ($c = 1; $c -le $Cycles; $c++) {
        $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try { $out = @(& $ps -NoProfile -File $Runner -Stage test -NoRestore -Filter $Filter 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
        finally { $ErrorActionPreference = $old }
        $done++
        if ($code -eq 0) { $pass++; Write-Output "LOAD-REPRO cycle $c/$Cycles PASS" }
        else {
            $fail++
            Write-Output "LOAD-REPRO cycle $c/$Cycles FAIL (exit $code)"
            $out | Select-Object -Last 5 | ForEach-Object { Write-Output "  $_" }
            if ($StopOnFail) { break }
        }
    }
}
finally {
    # Kill(true) ends the whole tree (.NET Core 3+): on Linux `powershell` can be a dotnet-tool shim whose pwsh child would
    # otherwise outlive the kill and keep burning CPU (and holding the caller's output pipe) until -MaxMinutes.
    # Windows PowerShell 5.1 (.NET Framework) has no Kill(bool): fall back to Kill().
    foreach ($bp in $started) {
        try {
            if (-not $bp.HasExited) {
                try { $bp.Kill($true) } catch [System.Management.Automation.MethodException] { $bp.Kill() }
            }
        } catch { }
    }
    foreach ($f in $burnOut) { try { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue } catch { } }
}
Write-Output "LOAD-REPRO pass $pass fail $fail of $done (burners $($started.Count))"
if ($fail -gt 0) { exit 1 }
exit 0
