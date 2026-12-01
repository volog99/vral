<#
.SYNOPSIS
  Cloud run cost and liveness report (TOKEN1, zero AI): actual vs estimate per run, anomalies notified once.
.DESCRIPTION
  Reads cloud-runs.json (`{"<id>": {status, since, url, estimate_usd, actual_usd, last_commit, notified}}`, the file the run
  poller writes, see CLOUD-RUNBOOK) and prints one `RUN <id> actual=<usd> est=<usd> ratio=<x>` line per run that has both numbers.
  Anomaly `cost`: actual > 2x estimate. Anomaly `stall`: run status active/running and no commit for more than 20 minutes
  (last_commit, else since). Each anomaly prints `NOTIFY <id> <reason>: <text>` and, unless -NoSend, goes out ONCE (-NoSend = preview, records nothing) through the
  existing scripts/cloud-notify.sh (kind INFO); the reason is stored only after that exited 0 in the run's `notified` list, so a second pass says
  nothing. -Id limits the pass to one run; -ActualUsd / -EstimateUsd / -LastCommit first update that run's entry.
  Estimates are estimates, never invoices (CLOUD-RUNBOOK F6). The file is rewritten atomically and only when something changed,
  under the same `<runsFile>.lock` as cloud-launch.ps1 (5 s wait, then exit 2) after a fresh re-read, so a concurrent entry survives;
  an unreadable or missing file is exit 2 and is never overwritten. Exit 0 ok, 2 usage/unreadable input.
.EXAMPLE
  powershell -NoProfile -File scripts/cloud-cost-report.ps1 -Id TOKEN1 -ActualUsd 12.5
#>
param(
    [string]$RunsFile = '',
    [string]$Id = '',
    [double]$ActualUsd = -1,
    [double]$EstimateUsd = -1,
    [string]$LastCommit = '',
    [string]$Now = '',
    [switch]$NoSend
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$inv = [Globalization.CultureInfo]::InvariantCulture
function Fail([string]$why) { [Console]::Error.WriteLine("cloud-cost-report: $why"); exit 2 }

if (-not $RunsFile) {
    $dir = if ($env:RYZHUK_SESSIONS_DIR) { $env:RYZHUK_SESSIONS_DIR } else { Join-Path $HOME '.claude/tools/sessions' }
    $RunsFile = Join-Path $dir 'cloud-runs.json'
}
if ([IO.Path]::GetFileName($RunsFile) -notmatch '^cloud-runs[A-Za-z0-9._-]*\.json$') { Fail 'runs file name must be cloud-runs*.json (this script never rewrites another JSON file)' }
if ($Id -and $Id -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$') { Fail 'bad -Id' }
if (-not (Test-Path -LiteralPath $RunsFile -PathType Leaf)) { Fail "runs file not found: $RunsFile" }
function Parse-Time([string]$s) {
    $t = [DateTimeOffset]::MinValue
    if ($s -and [DateTimeOffset]::TryParse($s, $inv, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$t)) { return $t }
    return $null
}
$nowT = if ($Now) { Parse-Time $Now } else { [DateTimeOffset]::UtcNow }
if ($null -eq $nowT) { Fail 'bad -Now' }
if ($LastCommit -and $null -eq (Parse-Time $LastCommit)) { Fail 'bad -LastCommit' }

try { $runs = [IO.File]::ReadAllText($RunsFile, $utf8).TrimStart([char]0xFEFF) | ConvertFrom-Json }
catch { Fail "cannot read $RunsFile : $($_.Exception.Message)" }
if ($runs -isnot [pscustomobject]) { Fail 'runs file is not a JSON object' }

$changed = $false
# every field change is also kept as a patch, replayed on a fresh read of the file under the lock before the rewrite
$patches = New-Object System.Collections.Generic.List[object]
function Put-Field($entry, [string]$name, $value) {
    if ($entry.PSObject.Properties[$name]) { $entry.$name = $value } else { $entry | Add-Member -NotePropertyName $name -NotePropertyValue $value }
}
function Set-Field([string]$rid, $entry, [string]$name, $value) {
    Put-Field $entry $name $value
    $patches.Add(@($rid, $name, $value))
}
if ($Id) {
    $e = $runs.PSObject.Properties[$Id]
    if (-not $e) { $runs | Add-Member -NotePropertyName $Id -NotePropertyValue ([pscustomobject]@{}); $e = $runs.PSObject.Properties[$Id] }
    if ($ActualUsd -ge 0) { Set-Field $Id $e.Value 'actual_usd' $ActualUsd; $changed = $true }
    if ($EstimateUsd -ge 0) { Set-Field $Id $e.Value 'estimate_usd' $EstimateUsd; $changed = $true }
    if ($LastCommit) { Set-Field $Id $e.Value 'last_commit' $LastCommit; $changed = $true }
}

foreach ($prop in @($runs.PSObject.Properties)) {
    $rid = $prop.Name
    if ($Id -and $rid -ne $Id) { continue }
    $r = $prop.Value
    if ($r -isnot [pscustomobject]) { continue }
    $notified = @()
    if ($r.notified) { $notified = @($r.notified | ForEach-Object { [string]$_ }) }
    $act = $null; $est = $null
    if ($null -ne $r.actual_usd) { $act = [double]$r.actual_usd }
    if ($null -ne $r.estimate_usd) { $est = [double]$r.estimate_usd }
    $reasons = New-Object System.Collections.Generic.List[string]
    if ($null -ne $act -and $null -ne $est) {
        $ratio = if ($est -gt 0) { $act / $est } else { 0 }
        Write-Output ("RUN {0} actual={1} est={2} ratio={3}" -f $rid, $act.ToString('0.##', $inv), $est.ToString('0.##', $inv), $ratio.ToString('0.00', $inv))
        if ($est -gt 0 -and $act -gt 2 * $est) { $reasons.Add("cost|cost $($act.ToString('0.##', $inv)) USD is over 2x the estimate of $($est.ToString('0.##', $inv))") }
    }
    $status = [string]$r.status
    if ($status -match '^(?i:active|running)$') {
        $ref = Parse-Time ([string]$r.last_commit)
        if ($null -eq $ref) { $ref = Parse-Time ([string]$r.since) }
        if ($null -ne $ref -and ($nowT - $ref).TotalMinutes -gt 20) {
            $reasons.Add("stall|no commit in $([int]($nowT - $ref).TotalMinutes) minutes")
        }
    }
    foreach ($x in $reasons) {
        $key, $msg = $x -split '\|', 2
        if ($notified -contains $key) { continue }
        $line = "$rid $key`: $msg"
        Write-Output "NOTIFY $line"
        # A notice counts as sent (and is recorded) only when cloud-notify.sh printed `cloud-notify: http 200`; -NoSend previews and records nothing.
        if ($NoSend) { continue }
        $sent = $false
        $sh = Join-Path $PSScriptRoot 'cloud-notify.sh'
        $bash = Get-Command bash -ErrorAction SilentlyContinue
        if ($bash -and (Test-Path -LiteralPath $sh)) {
            # cloud-notify.sh always exits 0 (also when skipped or the send failed): only its stdout line proves delivery.
            try { $o = (& $bash.Source $sh INFO cost-report $line) -join "`n"; $sent = ($LASTEXITCODE -eq 0 -and $o -match '(?m)^cloud-notify: http 200\s*$') } catch { $sent = $false }
        }
        if ($sent) {
            $notified += $key
            Set-Field $rid $r 'notified' @($notified)
            $changed = $true
        }
        else { Write-Output "NOTIFY-NOT-SENT $rid $key" }
    }
}

if ($changed) {
    # same exclusive lock as cloud-launch.ps1 (<runsFile>.lock, FileShare None), bounded wait of 5 s, then exit 2 with the file unchanged
    $lock = $null
    for ($i = 0; $i -lt 50; $i++) {
        try { $lock = New-Object IO.FileStream("$RunsFile.lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None); break }
        catch [IO.IOException] {
            if ($i -eq 0) { [Console]::Error.WriteLine('cloud-cost-report: waiting for the cloud-runs.json lock') }
            Start-Sleep -Milliseconds 100
        }
    }
    if (-not $lock) { Fail "cloud-runs.json is locked by another writer (waited 5 s; nothing was changed): retry in a moment" }
    $tmpFile = "$RunsFile.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        # re-read under the lock so an entry written since the first read (e.g. by cloud-launch.ps1) is never lost
        try { $fresh = [IO.File]::ReadAllText($RunsFile, $utf8).TrimStart([char]0xFEFF) | ConvertFrom-Json }
        catch { Fail "cannot re-read $RunsFile under the lock (nothing was changed): $($_.Exception.Message)" }
        if ($fresh -isnot [pscustomobject]) { Fail 'runs file is not a JSON object (nothing was changed)' }
        foreach ($pt in $patches) {
            $fe = $fresh.PSObject.Properties[$pt[0]]
            if (-not $fe) { $fresh | Add-Member -NotePropertyName $pt[0] -NotePropertyValue ([pscustomobject]@{}); $fe = $fresh.PSObject.Properties[$pt[0]] }
            if ($fe.Value -isnot [pscustomobject]) { Fail "entry $($pt[0]) is not an object (nothing was changed)" }
            Put-Field $fe.Value $pt[1] $pt[2]
        }
        [IO.File]::WriteAllText($tmpFile, ($fresh | ConvertTo-Json -Depth 10), $utf8)
        Move-Item -LiteralPath $tmpFile -Destination $RunsFile -Force
    }
    finally {
        Remove-Item -LiteralPath $tmpFile -Force -ErrorAction SilentlyContinue
        $lock.Dispose()
    }
}
exit 0
