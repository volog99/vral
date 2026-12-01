#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Registers (or removes) the per-user scheduled task "RyzhukAssistant-SyncGit" that keeps local main and origin/main aligned (SYNC2).

.DESCRIPTION
  powershell -NoProfile -File scripts/install-sync-task.ps1 [-Repo <main checkout>] [-IntervalMinutes 15] [-Uninstall] [-WhatIf]
  The task runs `powershell.exe -NoProfile -WindowStyle Hidden -File <pin>\sync-git.ps1 -Repo <repo> -Auto -Pinned` every N minutes,
  only while the owner is logged on (interactive logon, limited run level: no elevation, no stored password or any other credential).
  PINNED COPY: the task never runs code it pulled itself. At install time this script copies <repo>\scripts\sync-git.ps1,
  scan-range-guard.ps1 and publish-main-pr.ps1 (the helpers sync-git.ps1 loads / runs: SYNC3 publishes main through a PR) to %LOCALAPPDATA%\RyzhukAssistantSync\<first 12 hex of sha256(sync-git.ps1)>\
  with a pinned-manifest.json of their SHA-256; `sync-git.ps1 -Pinned` re-verifies all three at every start (`STOP 2 pinned copy modified`).
  After the sync scripts change in the repo the OWNER re-runs this installer: that is the only way the pinned copy is updated.
  sync-git.ps1 -Auto fast-forwards main from origin, pushes through gitleaks, deletes merged stray branches, never auto-resolves a
  divergence, and leaves <repo>\.git\sync-status.json for the owner and the coordinator to read.
  Idempotent: an identical task is left alone, a different one is replaced (same name). -Uninstall removes ONLY the task of that name;
  absent is not an error (exit 0 with a NOTE). -WhatIf prints the exact definition and changes nothing.
    exit 0   done, already installed, or (uninstall) not installed
    exit 1   the scheduler refused or failed
    exit 2   usage: bad -Repo / -IntervalMinutes (5..240) / extra argument, not Windows
  Self-test seam (only with RYZHUK_SELFTEST=1 and RYZHUK_SCHEDULER_FAKE_DIR=<existing dir>): the scheduler operations below are replaced by
  a task.json file in that directory, so the self-test never touches the real scheduler.
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Repo = '',
    [string]$IntervalMinutes = '15',
    [switch]$Uninstall,
    [switch]$WhatIf,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest = @()
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
$taskName = 'RyzhukAssistant-SyncGit'
$utf8 = New-Object Text.UTF8Encoding($false)

function Get-Sha256Hex([byte[]]$bytes) {
    $h = [Security.Cryptography.SHA256]::Create()
    try { return (($h.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') }) -join '') } finally { $h.Dispose() }
}
function Fail([int]$code, [string]$msg) {
    $clean = [regex]::Replace($msg, '[\x00-\x1f\x7f]', '?')
    if ($clean.Length -gt 240) { $clean = $clean.Substring(0, 240) }
    Write-Output "ERROR $clean"
    exit $code
}

# ---------------------------------------------------------------- scheduler operations (the seam: a hashtable of scriptblocks)
# Shape of a task description: Execute, Arguments, WorkingDirectory, IntervalMinutes.
$ops = @{
    Get = {
        param([string]$name)
        $t = Get-ScheduledTask -TaskName $name -TaskPath '\' -ErrorAction SilentlyContinue
        if (-not $t) { return $null }
        $a = @($t.Actions | Select-Object -First 1)[0]
        $trg = @($t.Triggers | Select-Object -First 1)[0]
        $mins = 0
        if ($trg -and $trg.Repetition -and $trg.Repetition.Interval) { try { $mins = [int][Xml.XmlConvert]::ToTimeSpan([string]$trg.Repetition.Interval).TotalMinutes } catch { $mins = 0 } }
        return [pscustomobject]@{ Execute = [string]$a.Execute; Arguments = [string]$a.Arguments; WorkingDirectory = [string]$a.WorkingDirectory; IntervalMinutes = $mins }
    }
    Register = {
        param([string]$name, $def)
        $action = New-ScheduledTaskAction -Execute $def.Execute -Argument $def.Arguments -WorkingDirectory $def.WorkingDirectory
        $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes $def.IntervalMinutes) -RepetitionDuration (New-TimeSpan -Days 3650)
        $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
        $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        $principal = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
        [void](Register-ScheduledTask -TaskName $name -TaskPath '\' -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Description 'Keeps local main and origin/main aligned (sync-git.ps1 -Auto)' -Force)
    }
    Unregister = {
        param([string]$name)
        Unregister-ScheduledTask -TaskName $name -TaskPath '\' -Confirm:$false
    }
}
if ($env:RYZHUK_SELFTEST -ceq '1' -and $env:RYZHUK_SCHEDULER_FAKE_DIR) {
    $fakeDir = $env:RYZHUK_SCHEDULER_FAKE_DIR
    if (-not (Test-Path -LiteralPath $fakeDir -PathType Container)) { Fail 2 'usage: RYZHUK_SCHEDULER_FAKE_DIR is not an existing directory' }
    $script:fakeFile = Join-Path $fakeDir 'task.json'
    $script:fakeFail = Join-Path $fakeDir 'fail.txt'
    $ops = @{
        Get = {
            param([string]$name)
            if (-not (Test-Path -LiteralPath $script:fakeFile -PathType Leaf)) { return $null }
            $d = [IO.File]::ReadAllText($script:fakeFile, $utf8) | ConvertFrom-Json
            if ([string]$d.Name -cne $name) { return $null }   # a task of another name is invisible, like in the real scheduler
            return [pscustomobject]@{ Execute = [string]$d.Execute; Arguments = [string]$d.Arguments; WorkingDirectory = [string]$d.WorkingDirectory; IntervalMinutes = [int]$d.IntervalMinutes }
        }
        Register = {
            param([string]$name, $def)
            if (Test-Path -LiteralPath $script:fakeFail) { throw 'fake scheduler refused the registration' }
            $o = [ordered]@{ Name = $name; Execute = $def.Execute; Arguments = $def.Arguments; WorkingDirectory = $def.WorkingDirectory; IntervalMinutes = $def.IntervalMinutes }
            [IO.File]::WriteAllText($script:fakeFile, ($o | ConvertTo-Json -Compress), $utf8)
        }
        Unregister = {
            param([string]$name)
            if (Test-Path -LiteralPath $script:fakeFail) { throw 'fake scheduler refused the removal' }
            if ($name -cne 'RyzhukAssistant-SyncGit') { throw 'fake scheduler: only the SyncGit task may be removed' }
            [IO.File]::Delete($script:fakeFile)
        }
    }
}

# ---------------------------------------------------------------- arguments
if ($Rest.Count -gt 0) { Fail 2 "usage: unknown or extra argument: $($Rest -join ' ')" }
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Fail 2 'usage: this script works on Windows only' }
if ($IntervalMinutes -cnotmatch '\A[0-9]{1,4}\z') { Fail 2 'usage: -IntervalMinutes must be a whole number 5..240' }
$interval = [int]$IntervalMinutes
if ($interval -lt 5 -or $interval -gt 240) { Fail 2 'usage: -IntervalMinutes must be 5..240' }

if (-not $Uninstall) {
    if (-not $Repo) { $Repo = Split-Path $PSScriptRoot -Parent }
    if ($Repo.Length -gt 200) { Fail 2 'usage: -Repo is longer than 200 characters' }
    if ($Repo -cnotmatch '\A[A-Za-z]:[\\/][^\x00-\x1f"*?<>|:]*\z') { Fail 2 'usage: -Repo must be a rooted drive-letter path (X:\...) without quotes, wildcards, streams or control characters' }
    if ($Repo -match '~\d') { Fail 2 'usage: -Repo must not contain an 8.3 short-name segment (~<digit>)' }
    foreach ($seg in $Repo.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($seg -ceq '.' -or $seg -ceq '..') { Fail 2 'usage: -Repo must not contain . or .. segments' }
        if ($seg -match '(?i)\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\..*)?\z') { Fail 2 'usage: -Repo contains a reserved device name' }
    }
    try { $repoFull = [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/') } catch { Fail 2 'usage: -Repo is not a valid path' }
    if ($repoFull.Length -le 2) { Fail 2 'usage: -Repo must not be a drive root' }
    if (-not (Test-Path -LiteralPath $repoFull -PathType Container)) { Fail 2 'usage: -Repo not found' }
    # no junction/symlink anywhere on the path: the task would run a script reached through a link
    $cur = $repoFull.Substring(0, 3)
    foreach ($seg in $repoFull.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        $cur = Join-Path $cur $seg
        if (([IO.File]::GetAttributes($cur) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Fail 2 'usage: -Repo must not pass through a junction, symlink or other reparse point' }
    }
    $syncScript = Join-Path $repoFull 'scripts\sync-git.ps1'
    if (-not (Test-Path -LiteralPath $syncScript -PathType Leaf)) { Fail 2 'usage: -Repo has no scripts\sync-git.ps1' }
    $guardScript = Join-Path $repoFull 'scripts\scan-range-guard.ps1'
    if (-not (Test-Path -LiteralPath $guardScript -PathType Leaf)) { Fail 2 'usage: -Repo has no scripts\scan-range-guard.ps1 (sync-git.ps1 helper)' }
    $publishScript = Join-Path $repoFull 'scripts\publish-main-pr.ps1'
    if (-not (Test-Path -LiteralPath $publishScript -PathType Leaf)) { Fail 2 'usage: -Repo has no scripts\publish-main-pr.ps1 (sync-git.ps1 -Push helper)' }
    # pinned copy location: outside the repo (a pull must not be able to change it), no reparse point on the existing part of the path
    $la = [string]$env:LOCALAPPDATA
    if ($la -cnotmatch '\A[A-Za-z]:[\\/][^\x00-\x1f"*?<>|:]*\z' -or $la.Length -gt 200) { Fail 2 'usage: LOCALAPPDATA is not a usable rooted drive-letter path' }
    foreach ($seg in $la.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) { if ($seg -ceq '.' -or $seg -ceq '..') { Fail 2 'usage: LOCALAPPDATA contains . or .. segments' } }
    $pinRoot = Join-Path ([IO.Path]::GetFullPath($la).TrimEnd('\', '/')) 'RyzhukAssistantSync'
    if (($pinRoot.TrimEnd('\', '/') + '\').StartsWith($repoFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail 2 'usage: the pinned copy folder must be outside the repository' }
    $cur = $pinRoot.Substring(0, 3)
    foreach ($seg in $pinRoot.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        $cur = Join-Path $cur $seg
        if (-not (Test-Path -LiteralPath $cur)) { break }
        if (([IO.File]::GetAttributes($cur) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Fail 2 'usage: the pinned copy folder must not pass through a reparse point' }
    }
    $pinFiles = @()
    foreach ($n in @('sync-git.ps1', 'scan-range-guard.ps1', 'publish-main-pr.ps1')) {
        $src = Join-Path $repoFull ('scripts\' + $n)
        if ((New-Object IO.FileInfo $src).Length -gt 2MB) { Fail 2 "usage: $n is larger than 2 MB" }
        $b = [IO.File]::ReadAllBytes($src)
        $pinFiles += [pscustomobject]@{ Name = $n; Src = $src; Bytes = $b; Hash = (Get-Sha256Hex $b); Dst = '' }
    }
    $pinDir = Join-Path $pinRoot $pinFiles[0].Hash.Substring(0, 12)
    foreach ($pf in $pinFiles) { $pf.Dst = Join-Path $pinDir $pf.Name }
    $pinSync = $pinFiles[0].Dst
    $pinManifest = Join-Path $pinDir 'pinned-manifest.json'
    # sync-git.ps1 refuses a linked worktree: the main checkout has a .git DIRECTORY
    if (-not (Test-Path -LiteralPath (Join-Path $repoFull '.git') -PathType Container)) { Fail 2 'usage: -Repo must be the main checkout (a .git directory), not a linked worktree' }
}

# ---------------------------------------------------------------- uninstall
try {
    if ($Uninstall) {
        $existing = & $ops.Get $taskName
        if (-not $existing) { Write-Output "NOTE scheduled task $taskName is not installed: nothing to remove"; exit 0 }
        if ($WhatIf) { Write-Output "[WhatIf] would remove the scheduled task $taskName (only that task)"; Write-Output 'Dry run done: nothing removed.'; exit 0 }
        & $ops.Unregister $taskName
        Write-Output "Removed the scheduled task $taskName (the pinned copy folder under LOCALAPPDATA\RyzhukAssistantSync is left in place)"
        exit 0
    }

    # ------------------------------------------------------------ install / update
    $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $argText = '-NoProfile -WindowStyle Hidden -File "' + $pinSync + '" -Repo "' + $repoFull + '" -Auto -Pinned'
    $def = [pscustomobject]@{ Execute = $exe; Arguments = $argText; WorkingDirectory = $repoFull; IntervalMinutes = $interval }
    $existing = & $ops.Get $taskName
    $same = $false
    if ($existing) {
        $same = ($existing.Execute -ieq $def.Execute -and $existing.Arguments -ceq $def.Arguments -and $existing.WorkingDirectory -ieq $def.WorkingDirectory -and [int]$existing.IntervalMinutes -eq $interval)
    }
    $verb = if ($existing) { 'update' } else { 'create' }
    if ($WhatIf) {
        Write-Output "[WhatIf] would $verb the per-user scheduled task $taskName$(if ($same) { ' (already identical: no change)' })"
        Write-Output "[WhatIf] command: $exe $argText"
        Write-Output "[WhatIf] working directory: $repoFull"
        foreach ($pf in $pinFiles) { Write-Output "[WhatIf] pin $($pf.Src) -> $($pf.Dst) sha256 $($pf.Hash)" }
        Write-Output "[WhatIf] pin manifest: $pinManifest"
        Write-Output "[WhatIf] every $interval minutes, only while the user is logged on, limited run level (no elevation), no stored credentials"
        Write-Output "[WhatIf] status file: $repoFull\.git\sync-status.json"
        Write-Output 'Dry run done: nothing registered.'
        exit 0
    }
    # pin first (idempotent): the task must never point at a pinned folder that is not complete and verified
    New-Item -ItemType Directory -Path $pinDir -Force | Out-Null
    foreach ($pf in $pinFiles) {
        $have = $null
        if (Test-Path -LiteralPath $pf.Dst -PathType Leaf) { $have = Get-Sha256Hex ([IO.File]::ReadAllBytes($pf.Dst)) }
        if ($have -cne $pf.Hash) { [IO.File]::WriteAllBytes($pf.Dst, $pf.Bytes) }
    }
    $manJson = ([ordered]@{ version = 1; files = ([ordered]@{ 'sync-git.ps1' = $pinFiles[0].Hash; 'scan-range-guard.ps1' = $pinFiles[1].Hash; 'publish-main-pr.ps1' = $pinFiles[2].Hash }) } | ConvertTo-Json -Compress)
    [IO.File]::WriteAllText($pinManifest, $manJson + "`n", $utf8)
    foreach ($pf in $pinFiles) {
        if ((Get-Sha256Hex ([IO.File]::ReadAllBytes($pf.Dst))) -cne $pf.Hash) { throw "pinned copy of $($pf.Name) does not verify after the copy" }
    }
    Write-Output "Pinned copy ready: $pinDir"
    if ($same) { Write-Output "Scheduled task $taskName already installed with this definition (every $interval minutes)"; exit 0 }
    & $ops.Register $taskName $def
    Write-Output "Scheduled task $taskName $(if ($existing) { 'updated' } else { 'created' }): every $interval minutes, status file $repoFull\.git\sync-status.json"
    exit 0
}
catch {
    Fail 1 "scheduler operation failed: $($_.Exception.Message)"
}
