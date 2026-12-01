# GATE3: register (idempotent) the Task Scheduler job that runs gate_idle.py every 10 minutes. NOT run by any build.
#   powershell -NoProfile -File register-gate-idle.ps1            register RyzhukGateIdle in DRY-RUN (the default: decides and logs, starts NO gate)
#   powershell -NoProfile -File register-gate-idle.ps1 -Apply     arm it: it may start the full gate on main when the machine is idle
#   powershell -NoProfile -File register-gate-idle.ps1 -Remove    remove it
# -Repo is the MAIN checkout (must contain scripts\verify.ps1); gate_idle.py is expected next to this script (the sessions dir).
# Decisions go to gate-idle.log in the sessions dir (pythonw has no console).
param([switch]$Remove, [switch]$Apply, [string]$Repo = 'C:\Users\volob\Desktop\Ryzhuk Assistant')
$ErrorActionPreference = 'Stop'
$name = 'RyzhukGateIdle'
if ($Remove) { Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue; "removed $name"; exit 0 }
$script = Join-Path $PSScriptRoot 'gate_idle.py'
if (-not (Test-Path -LiteralPath $script)) { Write-Host "ERRORE: $script not found"; exit 2 }
if ($Repo -notmatch '\A[A-Za-z]:[\\/]' -or $Repo -match '[\x00"`;&|<>]' -or -not (Test-Path -LiteralPath (Join-Path $Repo 'scripts\verify.ps1'))) {
    Write-Host "ERRORE: -Repo must be an absolute path of the main checkout (scripts\verify.ps1 missing)"; exit 2
}
# a real Python install only: the WindowsApps "python.exe" is a Store stub with no pythonw.exe next to it
$py = ''
foreach ($cmd in @(Get-Command python -All -CommandType Application -ErrorAction SilentlyContinue)) {
    if ($cmd.Source -match '\\WindowsApps\\') { continue }
    $cand = Join-Path (Split-Path $cmd.Source) 'pythonw.exe'
    if (Test-Path -LiteralPath $cand -PathType Leaf) { $py = $cand; break }
}
if (-not $py) { Write-Host 'ERRORE: no real pythonw.exe found next to a non-WindowsApps python.exe on PATH (install Python or fix PATH)'; exit 2 }
$arg = "-I `"$script`" --repo `"$Repo`""
if (-not $Apply) { $arg += ' --dry-run' }
$action = New-ScheduledTaskAction -Execute $py -Argument $arg
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 10)
# one run takes seconds (it only decides and spawns); a second instance is refused by the scheduler AND by the script lock
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
$mode = if ($Apply) { 'APPLY (armed)' } else { 'DRY-RUN' }
"registered $name [$mode] (every 10 min): $py $arg"
