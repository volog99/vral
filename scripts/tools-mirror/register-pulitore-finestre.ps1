# PROC-AUTO1-B: register (idempotent) the Task Scheduler job that runs pulitore_finestre.py every 10 minutes. NOT run by any build.
#   powershell -NoProfile -File register-pulitore-finestre.ps1            create/update RyzhukPulitoreFinestre (APPLY mode, no flags)
#   powershell -NoProfile -File register-pulitore-finestre.ps1 -Remove    remove it
#   powershell -NoProfile -File register-pulitore-finestre.ps1 -DryRun    register it with --dry-run (plan only, closes nothing)
param([switch]$Remove, [switch]$DryRun)
$ErrorActionPreference = 'Stop'
$name = 'RyzhukPulitoreFinestre'
if ($Remove) { Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue; "removed $name"; exit 0 }
$py = Join-Path (Split-Path (Get-Command python).Source) 'pythonw.exe'
$script = Join-Path $PSScriptRoot 'pulitore_finestre.py'
if (-not (Test-Path -LiteralPath $script)) { Write-Host "ERRORE: $script not found"; exit 2 }
$arg = "-I `"$script`""
if ($DryRun) { $arg += ' --dry-run' }
$action = New-ScheduledTaskAction -Execute $py -Argument $arg
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 10)
# one run takes ~1 min (two 25 s sampling gaps); a second instance is refused by the scheduler AND by the script lock
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
"registered $name (every 10 min): $py $arg"
