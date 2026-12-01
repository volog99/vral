<#
.SYNOPSIS
  RAM Guard: frees RAM by closing useless processes under memory pressure (spec docs/superpowers/specs/2026-10-16-ram-guard-design.md).
.DESCRIPTION
  Exactly one action:
    -Run        the guard loop (what the scheduled task starts). Mode comes from ram-guard.json; 'active' only closes
                processes after -Arm (marker file) and never while ram-guard.off or emergency-stop.flag exist.
    -Arm        validate the config, write mode=active + the armed marker + an 'armed' event (explicit owner decision).
    -Disarm     remove the marker and set mode=observe.
    -Stop       create ram-guard.off: the guard keeps observing but closes nothing (delete the file to resume).
    -Status     print mode, armed flag, stop flags, degraded sources and the last events (read only).
    -Install    register the scheduled task 'RyzhukRamGuard' at user logon (current user, no elevation); idempotent.
    -Uninstall  remove that task.
  -AllowWorktree lets -Install register a script that lives under .claude\worktrees (refused by default).
  -WhatIf makes -Arm, -Disarm, -Stop, -Install and -Uninstall change nothing.
  Data dir: %LOCALAPPDATA%\RyzhukRamGuard, or the absolute path in RYZHUK_RAMGUARD_DATA (tests).
  Exit codes: 0 ok, 1 operation failed, 2 usage or invalid / unreadable configuration (the guard does not start).
  Hidden test options: -MaxCycles N (stop -Run after N cycles), -IntervalSeconds S (override cycle_seconds), -TaskName.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'None', PositionalBinding = $false)]
param(
    [switch]$Run,
    [switch]$Arm,
    [switch]$Disarm,
    [switch]$Stop,
    [switch]$Status,
    [switch]$Install,
    [switch]$Uninstall,
    [switch]$AllowWorktree,
    [string]$TaskName = 'RyzhukRamGuard',
    [string]$MaxCycles = '0',
    [string]$IntervalSeconds = '-1',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest = @()
)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

function Exit-Usage([string]$Why) {
    if ($Why) { [Console]::Error.WriteLine('RAM Guard: ' + $Why) }
    [Console]::Error.WriteLine('Uso: ram-guard.ps1 -Run | -Arm | -Disarm | -Stop | -Status | -Install | -Uninstall [-WhatIf]')
    exit 2
}

if (@($Rest | Where-Object { $_ }).Count -gt 0) { Exit-Usage ('argomento non riconosciuto: ' + [string]$Rest[0]) }
$actions = @($Run, $Arm, $Disarm, $Stop, $Status, $Install, $Uninstall | Where-Object { $_ })
if ($actions.Count -ne 1) { Exit-Usage 'serve esattamente una azione.' }

$cycleLimit = 0
$cycleSeconds = -1
if ($MaxCycles -cnotmatch '^[0-9]{1,9}$') { Exit-Usage '-MaxCycles deve essere un intero >= 0.' }
$cycleLimit = [int]$MaxCycles
if ($IntervalSeconds -cnotmatch '^(-1|[0-9]{1,4})$') { Exit-Usage '-IntervalSeconds deve essere -1 oppure un intero tra 0 e 3600.' }
$cycleSeconds = [int]$IntervalSeconds
if ($cycleSeconds -gt 3600) { Exit-Usage '-IntervalSeconds deve essere -1 oppure un intero tra 0 e 3600.' }
if ($TaskName -cnotmatch '^[A-Za-z0-9_.-]{1,64}$') { Exit-Usage 'nome attivita non valido (solo lettere, cifre, _ . -, massimo 64).' }

$moduleDir = Join-Path (Split-Path -Parent $PSCommandPath) 'ram-guard'
try {
    foreach ($m in 'DenyList.ps1', 'Events.ps1', 'Config.ps1', 'Protect.ps1', 'Classify.ps1', 'Facts.ps1', 'Cycle.ps1', 'Cli.ps1') {
        . (Join-Path $moduleDir $m)
    }
}
catch {
    [Console]::Error.WriteLine('RAM Guard: moduli non caricabili: ' + $_.Exception.Message)
    exit 2
}

$code = 1
try {
    if ($Run) { $code = [int](Invoke-RamGuardRun -MaxCycles $cycleLimit -IntervalSeconds $cycleSeconds) }
    elseif ($Status) { $code = [int](Invoke-RamGuardStatus) }
    elseif ($Arm) { $code = [int](Invoke-RamGuardArm ([bool]$PSCmdlet.ShouldProcess('RAM Guard', 'armare (mode=active + marker)'))) }
    elseif ($Disarm) { $code = [int](Invoke-RamGuardDisarm ([bool]$PSCmdlet.ShouldProcess('RAM Guard', 'disarmare (marker + mode=observe)'))) }
    elseif ($Stop) { $code = [int](Invoke-RamGuardStop ([bool]$PSCmdlet.ShouldProcess('RAM Guard', 'creare ram-guard.off'))) }
    elseif ($Install) { $code = [int](Invoke-RamGuardInstall $TaskName ([IO.Path]::GetFullPath($PSCommandPath)) ([bool]$PSCmdlet.ShouldProcess($TaskName, 'registrare attivita pianificata')) ([bool]$AllowWorktree)) }
    elseif ($Uninstall) { $code = [int](Invoke-RamGuardUninstall $TaskName ([bool]$PSCmdlet.ShouldProcess($TaskName, 'rimuovere attivita pianificata'))) }
}
catch {
    [Console]::Error.WriteLine('RAM Guard: errore inatteso: ' + $_.Exception.Message)
    $code = 1
}
exit $code
