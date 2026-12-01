<#
.SYNOPSIS
  Installs (or removes) the scheduled task "RyzhukLeakGuard" that runs leak-guard.ps1 as SYSTEM every 30 minutes (LEAKGUARD1).

.DESCRIPTION
  powershell -NoProfile -File scripts/leak-guard/install-leak-guard.ps1 [-Uninstall]      (run ONCE by the owner from an elevated prompt)
  Copies leak-guard.ps1 to ProgramData\RyzhukLeakGuard\ (the task never runs the repo copy), sets that folder's ACL without inheritance
  (owner Administrators; SYSTEM and Administrators FullControl, Users ReadAndExecute); the folder is created with that ACL in one step
  and must pass a full check (no link, trusted owner, no write right for others, only its own files) before it registers the task: principal SYSTEM, every 30 minutes,
  action powershell.exe -NoProfile -File <copy>. -Uninstall removes only the task (folder and log stay).
    exit 0 done      exit 1 the scheduler or a file operation failed      exit 2 usage: extra argument, not Windows, not elevated, execution policy that blocks the guard
  Self-test seam (only with RYZHUK_SELFTEST=1 and RYZHUK_SCHEDULER_FAKE_DIR=<existing dir>): the scheduler is a task.json file in that
  directory, ProgramData is <dir>\ProgramData, elevation is read from RYZHUK_SELFTEST_ELEVATED (1 = elevated) and the folder owner is not changed;
  RYZHUK_SELFTEST_UNTRUSTED_COPY=1 makes the check after the copy fail (the copy and its folder are then deleted before the exit);
  RYZHUK_SELFTEST_UNTRUSTED_FOLDER=1 makes the re-check after the folder is created fail; RYZHUK_SELFTEST_UNREGISTER_FAILS=1 makes the fake
  unregister a no-op (the task stays, as after a non-terminating scheduler error). Any earlier task is unregistered before the folder checks.
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch]$Uninstall,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest = @()
)

$ErrorActionPreference = 'Stop'
$taskName = 'RyzhukLeakGuard'
$utf8 = New-Object Text.UTF8Encoding($false)
$isWin = ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)
function Fail([int]$code, [string]$msg) {
    $clean = [regex]::Replace($msg, '[\x00-\x1f\x7f]', '?')
    if ($clean.Length -gt 240) { $clean = $clean.Substring(0, 240) }
    Write-Output "ERROR $clean"
    exit $code
}

# ---------------------------------------------------------------- seams: scheduler, ProgramData, elevation (same shape as install-sync-task.ps1)
$ops = @{
    Get = { param([string]$name) return (Get-ScheduledTask -TaskName $name -TaskPath '\' -ErrorAction SilentlyContinue) }
    Register = {
        param([string]$name, $def)
        $action = New-ScheduledTaskAction -Execute $def.Execute -Argument $def.Arguments
        $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes $def.IntervalMinutes) -RepetitionDuration (New-TimeSpan -Days 3650)
        $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 10)
        $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
        [void](Register-ScheduledTask -TaskName $name -TaskPath '\' -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Description 'Restarts AASSvc/ASMSvc when they leak handles (leak-guard.ps1)' -Force -ErrorAction Stop)
    }
    # -ErrorAction Stop is explicit: the script-scope preference does not reach the ScheduledTasks (CDXML) module functions
    Unregister = { param([string]$name) Unregister-ScheduledTask -TaskName $name -TaskPath '\' -Confirm:$false -ErrorAction Stop }
}
$fake = ($env:RYZHUK_SELFTEST -ceq '1' -and $env:RYZHUK_SCHEDULER_FAKE_DIR)
if ($fake) {
    $fakeDir = $env:RYZHUK_SCHEDULER_FAKE_DIR
    if (-not (Test-Path -LiteralPath $fakeDir -PathType Container)) { Fail 2 'usage: RYZHUK_SCHEDULER_FAKE_DIR is not an existing directory' }
    $script:fakeFile = Join-Path $fakeDir 'task.json'
    $programData = Join-Path $fakeDir 'ProgramData'
    $elevated = ($env:RYZHUK_SELFTEST_ELEVATED -ceq '1')
    $ops = @{
        Get = {
            param([string]$name)
            if (-not (Test-Path -LiteralPath $script:fakeFile -PathType Leaf)) { return $null }
            $d = [IO.File]::ReadAllText($script:fakeFile, $utf8) | ConvertFrom-Json
            if ([string]$d.Name -cne $name) { return $null }
            return $d
        }
        Register = {
            param([string]$name, $def)
            $o = [ordered]@{ Name = $name; UserId = 'SYSTEM'; Execute = $def.Execute; Arguments = $def.Arguments; IntervalMinutes = $def.IntervalMinutes }
            [IO.File]::WriteAllText($script:fakeFile, ($o | ConvertTo-Json -Compress), $utf8)
        }
        Unregister = {
            param([string]$name)
            if ($name -cne 'RyzhukLeakGuard') { throw 'fake scheduler: only the RyzhukLeakGuard task may be removed' }
            # like a non-terminating scheduler error: no exception, the task stays registered
            if ($env:RYZHUK_SELFTEST_UNREGISTER_FAILS -ceq '1') { return }
            [IO.File]::Delete($script:fakeFile)
        }
    }
}
else {
    if (-not $isWin) { Fail 2 'usage: this script works on Windows only' }
    $programData = [Environment]::GetFolderPath('CommonApplicationData')
    $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if ($Rest.Count -gt 0) { Fail 2 "usage: unknown or extra argument: $($Rest -join ' ')" }
if (-not $elevated) { Fail 2 'not elevated: run this installer from an administrator PowerShell (the task runs as SYSTEM). Nothing was changed.' }

$src = Join-Path $PSScriptRoot 'leak-guard.ps1'
$dest = Join-Path $programData 'RyzhukLeakGuard'
$copy = Join-Path $dest 'leak-guard.ps1'

# Owners a SYSTEM task may trust: only Administrators and SYSTEM (the installing user's own SID also runs unelevated code, so it is never trusted). Fake mode on Windows: the test user owns its throwaway folder and gets FullControl to clean it up.
$trustedOwners = @('S-1-5-32-544', 'S-1-5-18')
if ($fake -and $isWin) { $trustedOwners += [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }

function New-GuardAcl {
    $sid = { param([string]$s) New-Object Security.Principal.SecurityIdentifier($s) }
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    if (-not $fake) { $acl.SetOwner((& $sid 'S-1-5-32-544')) }
    $inh = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    $none = [Security.AccessControl.PropagationFlags]::None
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((& $sid 'S-1-5-18'), 'FullControl', $inh, $none, 'Allow')))
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((& $sid 'S-1-5-32-544'), 'FullControl', $inh, $none, 'Allow')))
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((& $sid 'S-1-5-32-545'), 'ReadAndExecute', $inh, $none, 'Allow')))
    if ($fake) { $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule([Security.Principal.WindowsIdentity]::GetCurrent().User, 'FullControl', $inh, $none, 'Allow'))) }
    return $acl
}

function Test-IsLink([string]$path) { return (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0) }

# Folder the task may run from: no link, a trusted owner, inheritance off, Users without any write right; only the guard's own files inside.
function Get-GuardFolderProblem([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Container)) { return 'missing' }
    if (Test-IsLink $path) { return 'is a junction or symlink' }
    foreach ($i in @(Get-ChildItem -LiteralPath $path -Force)) {
        if ($i.PSIsContainer -or (Test-IsLink $i.FullName) -or @('leak-guard.ps1', 'guard.log', 'guard.log.1') -notcontains $i.Name) { return "holds an unexpected entry: $($i.Name)" }
    }
    if (-not $isWin) { return '' }
    $write = [Security.AccessControl.FileSystemRights]'Write, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership'
    foreach ($p in @($path) + @(Get-ChildItem -LiteralPath $path -Force | Select-Object -ExpandProperty FullName)) {
        $acl = Get-Acl -LiteralPath $p
        if ($trustedOwners -notcontains $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value) { return "$p is not owned by Administrators or SYSTEM" }
        foreach ($r in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
            if ($r.AccessControlType -eq 'Allow' -and ($r.FileSystemRights -band $write) -ne 0 -and $trustedOwners -notcontains $r.IdentityReference.Value) { return "$p grants write access to $($r.IdentityReference.Value)" }
        }
    }
    if (-not (Get-Acl -LiteralPath $path).AreAccessRulesProtected) { return 'inherits permissions from ProgramData' }
    return ''
}

$stillThere = "the earlier scheduled task $taskName could NOT be removed and is still registered: nothing else was changed (folder untouched). Remove it by hand in Task Scheduler, then re-run"
try {
    if ($Uninstall) {
        if (-not (& $ops.Get $taskName)) { Write-Output "NOTE scheduled task $taskName is not installed: nothing to remove"; exit 0 }
        & $ops.Unregister $taskName
        if (& $ops.Get $taskName) { Fail 1 $stillThere }
        Write-Output "Removed the scheduled task $taskName (the folder $dest and its log are left in place)"
        exit 0
    }
    if (-not $fake) {
        # SYSTEM runs the copy unsigned: a Restricted/AllSigned/Undefined machine policy would make every run fail silently
        $pol = [string](Get-ExecutionPolicy -Scope MachinePolicy)
        if ($pol -ceq 'Undefined') { $pol = [string](Get-ExecutionPolicy -Scope LocalMachine) }
        if (@('RemoteSigned', 'Unrestricted', 'Bypass') -notcontains $pol) { Fail 2 "the LocalMachine execution policy is ${pol}: SYSTEM could not run the guard. Set it to RemoteSigned first (Set-ExecutionPolicy RemoteSigned -Scope LocalMachine). Nothing was changed." }
    }
    # a re-install: the earlier task goes first, before the source and folder checks, so a refusal or an exception never leaves a SYSTEM task
    # that would run whatever an unelevated process later puts in the folder; a removal that silently did not happen stops everything here
    $prior = 'no earlier task was registered'
    if (& $ops.Get $taskName) {
        & $ops.Unregister $taskName
        if (& $ops.Get $taskName) { Fail 1 $stillThere }
        $prior = 'the earlier task was unregistered'
    }
    if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { Fail 2 "usage: leak-guard.ps1 not found next to the installer ($prior): $src" }
    $bytes = [IO.File]::ReadAllBytes($src)
    if (Test-Path -LiteralPath $dest) {
        # ProgramData lets any user create a folder: an existing one is reused only if it already passes the full check (a re-install)
        $why = Get-GuardFolderProblem $dest
        if ($why) { Fail 1 "$dest already exists and $why`: delete it by hand, then re-run ($prior)" }
    }
    elseif ($isWin) {
        $di = New-Object IO.DirectoryInfo($dest)
        if ($PSVersionTable.PSEdition -ceq 'Desktop') { $di.Create((New-GuardAcl)) } else { [IO.FileSystemAclExtensions]::Create($di, (New-GuardAcl)) }
    }
    else { [void][IO.Directory]::CreateDirectory($dest) }
    # created with its final ACL in one step; re-checked in case someone else created it in between
    $why = Get-GuardFolderProblem $dest
    if ($fake -and $env:RYZHUK_SELFTEST_UNTRUSTED_FOLDER -ceq '1') { $why = 'fails the re-check (self-test folder)' }
    if ($why) { Fail 1 "$dest $why`: delete it by hand, then re-run ($prior)" }
    if (Test-Path -LiteralPath $copy) { [IO.File]::Delete($copy) }
    $fs = [IO.File]::Open($copy, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
    # no owner change afterwards: if the elevated token's default owner is the user SID, the check below fails closed (no window where the user owns it)
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($copy)) -cne [Convert]::ToBase64String($bytes)) { throw 'the copy does not match leak-guard.ps1' }
    $why = Get-GuardFolderProblem $dest
    if ($fake -and $env:RYZHUK_SELFTEST_UNTRUSTED_COPY -ceq '1') { $why = "$copy is not owned by Administrators or SYSTEM (self-test)" }
    if ($why) {
        # no task points here any more: delete the copy and the folder file by file (never through a junction or symlink, never recursively)
        if (-not (Test-IsLink $dest)) {
            foreach ($n in @('leak-guard.ps1', 'guard.log', 'guard.log.1')) { $f = Join-Path $dest $n; if (Test-Path -LiteralPath $f -PathType Leaf) { [IO.File]::Delete($f) } }
            [IO.Directory]::Delete($dest)
        }
        Fail 1 "after the copy: no task registered (any earlier one was removed), copy and folder deleted unless the folder is a link; $dest $why"
    }
    $exe = 'powershell.exe'
    if ($isWin) { $exe = Join-Path ([Environment]::GetFolderPath('System')) 'WindowsPowerShell\v1.0\powershell.exe' }
    $def = [pscustomobject]@{ Execute = $exe; Arguments = ('-NoProfile -File "' + $copy + '"'); IntervalMinutes = 30 }
    & $ops.Register $taskName $def
    Write-Output "Scheduled task $taskName registered: SYSTEM, every 30 minutes, runs $copy (log: $dest\guard.log)"
    exit 0
}
catch {
    Fail 1 "install failed: $($_.Exception.Message)"
}
