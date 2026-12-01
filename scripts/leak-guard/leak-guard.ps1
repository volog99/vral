<#
.SYNOPSIS
  Leak guard (LEAKGUARD1): restarts a known service whose process leaks handles, to give back the kernel pool it holds.

.DESCRIPTION
  Runs as SYSTEM from the scheduled task "RyzhukLeakGuard" (scripts/leak-guard/install-leak-guard.ps1), every 30 minutes, from the copy in
  ProgramData\RyzhukLeakGuard. Why: on 2026-10-28 the Acer services AASSvc and ASMSvc held ~750,000 handles and ~6.6 GB of kernel pool.
  The whitelist and the threshold are literals in this file: no parameters, no environment variables, no config file can change them.
  Only Restart-Service on a whitelisted service; no process is ever killed. One log line per action in ProgramData\RyzhukLeakGuard\guard.log:
    ISO8601|service|pid|handles_before|action|handles_after      action: restarted, skipped-ratelimit, failed
  At most one restart per service per 60 minutes (read from the log). The log rotates to guard.log.1 above 1 MB.
    exit 0   done (also: nothing to do)      exit 1   a restart failed or the log is unreadable (no action)      exit 2   not Windows
  Dot-sourced (the self-test) it only defines the functions and returns.
#>

function Get-LeakGuardWhitelist { return @('AASSvc', 'ASMSvc') }
function Get-LeakGuardThreshold { return [long]100000 }

function Test-RecentRestart([string]$Service, [string[]]$LogLines, [DateTimeOffset]$Now) {
    foreach ($l in @($LogLines)) {
        if (-not $l) { continue }
        $f = $l.Split('|')
        if ($f.Count -ne 6 -or $f[4] -cne 'restarted' -or -not [string]::Equals($f[1], $Service, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $t = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($f[0], [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$t)) { continue }
        $age = ($Now - $t).TotalMinutes
        if ($age -lt 60 -and $age -gt -60) { return $true }
    }
    return $false
}

# Pure: samples are objects with Service, Pid, Handles. Returns one object per whitelisted service above the threshold, Action restart or skipped-ratelimit.
function Get-LeakDecision($Samples, [string[]]$LogLines = @(), [DateTimeOffset]$Now = [DateTimeOffset]::UtcNow) {
    $done = @{}
    foreach ($s in @($Samples)) {
        if ($null -eq $s) { continue }
        $canon = $null
        foreach ($w in Get-LeakGuardWhitelist) { if ([string]::Equals($w, [string]$s.Service, [StringComparison]::OrdinalIgnoreCase)) { $canon = $w } }
        if (-not $canon -or $done.ContainsKey($canon)) { continue }
        $h = [long]0
        if (-not [long]::TryParse([string]$s.Handles, [ref]$h) -or $h -le (Get-LeakGuardThreshold)) { continue }
        $done[$canon] = $true
        $action = 'restart'
        if (Test-RecentRestart $canon $LogLines $Now) { $action = 'skipped-ratelimit' }
        [pscustomobject]@{ Service = $canon; Pid = [int]$s.Pid; Handles = $h; Action = $action }
    }
}

function Format-GuardLogLine([DateTimeOffset]$Time, [string]$Service, [int]$ProcessId, [long]$Before, [string]$Action, [string]$After) {
    $svc = [regex]::Replace($Service, '[\x00-\x1f\x7f|]', '?')
    return ($Time.ToUniversalTime().ToString('o') + '|' + $svc + '|' + $ProcessId + '|' + $Before + '|' + $Action + '|' + $After)
}

function Write-GuardLog([string]$Path, [string]$Line) {
    $utf8 = New-Object Text.UTF8Encoding($false)
    if ((Test-Path -LiteralPath $Path -PathType Leaf) -and (New-Object IO.FileInfo $Path).Length -gt 1MB) {
        $old = $Path + '.1'
        if (Test-Path -LiteralPath $old) { [IO.File]::Delete($old) }
        [IO.File]::Move($Path, $old)
    }
    [IO.File]::AppendAllText($Path, $Line + "`n", $utf8)
}

function Read-GuardLog([string]$Path) {
    $utf8 = New-Object Text.UTF8Encoding($false)
    $lines = @()
    foreach ($p in @(($Path + '.1'), $Path)) {
        if (Test-Path -LiteralPath $p -PathType Leaf) { $lines += [IO.File]::ReadAllLines($p, $utf8) }
    }
    return $lines
}

function Get-ServiceSample([string]$Name) {
    $svc = Get-CimInstance -ClassName Win32_Service -Filter ("Name='" + $Name + "'") -ErrorAction SilentlyContinue
    if (-not $svc -or [int]$svc.ProcessId -le 0) { return $null }
    $p = Get-Process -Id ([int]$svc.ProcessId) -ErrorAction SilentlyContinue
    if (-not $p) { return $null }
    return [pscustomobject]@{ Service = [string]$svc.Name; Pid = [int]$svc.ProcessId; Handles = [long]$p.HandleCount }
}

if ($MyInvocation.InvocationName -eq '.') { return }

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Write-Output 'ERROR leak-guard works on Windows only'; exit 2 }
$logPath = Join-Path (Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'RyzhukLeakGuard') 'guard.log'
try { $logLines = Read-GuardLog $logPath } catch { Write-Output 'ERROR guard.log is unreadable: no action (the rate limit cannot be checked)'; exit 1 }
$samples = @()
foreach ($n in Get-LeakGuardWhitelist) { $smp = Get-ServiceSample $n; if ($smp) { $samples += $smp } }
$code = 0
foreach ($d in @(Get-LeakDecision -Samples $samples -LogLines $logLines -Now ([DateTimeOffset]::UtcNow))) {
    $action = 'skipped-ratelimit'
    $after = '-'
    if ($d.Action -ceq 'restart') {
        try {
            Restart-Service -Name $d.Service -Force -ErrorAction Stop
            $action = 'restarted'
            $now = Get-ServiceSample $d.Service
            if ($now) { $after = [string]$now.Handles }
        }
        catch { $action = 'failed'; $code = 1 }
    }
    try { Write-GuardLog -Path $logPath -Line (Format-GuardLogLine -Time ([DateTimeOffset]::UtcNow) -Service $d.Service -ProcessId $d.Pid -Before $d.Handles -Action $action -After $after) }
    catch { Write-Output "ERROR cannot write guard.log: $($d.Service) $action not recorded"; $code = 1 }
    Write-Output "$($d.Service) $action (handles $($d.Handles) -> $after)"
}
exit $code
