<#
.SYNOPSIS
  CI failure triage at zero AI tokens (TOOLS1, DEC-032): check runs of one commit and, for every failed job, the failed
  test names, their first error line and the `Failed!  - ...` summary line, read from the job log.

.DESCRIPTION
  Uses `gh api` only (no other network, never writes). Calls:
    gh api repos/<repo>/pulls/<n>                               (only with -Pr: the PR head sha)
    gh api repos/<repo>/commits/<sha>/check-runs?per_page=100   (one line per run: `name status conclusion`)
    gh api repos/<repo>/actions/jobs/<id>/logs                   (each run with conclusion failure/timed_out; Actions run id = job id)
  -Pr without -Sha reports the PR head. -Pr with -Sha of another commit prints `STALE: <sha12> is not the PR head <head12>`
  first (a notification about an older push) and then reports the given -Sha.
  Output is capped at 40 lines (the last one says `TRUNCATED: N more line(s); rerun with -All`) unless -All. Printed text is
  stripped of ANSI codes and control characters and every line is cut to 200 characters.
  A gh/API failure or malformed JSON prints one `GH-ERROR ...` line and still exits 0 (a report, not a gate).
  Exit codes: 0 ok, 2 usage error, 3 gh not found on PATH.

.EXAMPLE
  powershell -NoProfile -File scripts/ci-failures.ps1 -Pr 42
  powershell -NoProfile -File scripts/ci-failures.ps1 -Pr 42 -Sha 1a2b3c4d5e6f -All
#>
param(
    [string]$Sha = '',
    [string]$Pr = '',
    [string]$Repo = '',
    [switch]$All
)

$ErrorActionPreference = 'Stop'
$MaxLines = 40
$MaxChars = 200
$out = New-Object System.Collections.Generic.List[string]

function Stop-Usage([string]$msg) {
    Write-Output "ci-failures: $msg"
    exit 2
}

# Printable, single-line, capped: ANSI sequences removed, other control chars (NUL, CR, ESC...) become '?'.
function Clean([string]$s) {
    if ($null -eq $s) { return '' }
    $t = $s -replace '\x1b\[[0-9;?]*[ -/]*[@-~]', ''
    $t = $t -replace '[\x00-\x08\x0a-\x1f\x7f\ufeff]', '?'
    $t = $t -replace '\t', ' '
    if ($t.Length -gt $MaxChars) { $t = $t.Substring(0, $MaxChars) }
    return $t
}

# Runs `gh api <path>`; returns @{ Ok; Text; Err }. stdout lines are joined with LF (callers split on LF/CRLF only).
function Invoke-GhApi([string]$apiPath) {
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $prevEnc = $null
    try { $prevEnc = [Console]::OutputEncoding; [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { $prevEnc = $null }
    $global:LASTEXITCODE = 0
    try { $raw = @(& $script:gh 'api' $apiPath 2>&1) }
    finally {
        $ErrorActionPreference = $prevPref
        if ($null -ne $prevEnc) { try { [Console]::OutputEncoding = $prevEnc } catch { } }
    }
    $code = $LASTEXITCODE
    $stdout = New-Object System.Collections.Generic.List[string]
    $err = ''
    foreach ($item in $raw) {
        if ($item -is [System.Management.Automation.ErrorRecord]) { if (-not $err) { $err = "$item" } }
        else { $stdout.Add("$item") }
    }
    return @{ Ok = ($code -eq 0); Text = ($stdout -join "`n"); Err = "exit $code $err".Trim() }
}

function Get-Json([string]$apiPath) {
    $r = Invoke-GhApi $apiPath
    if (-not $r.Ok) { $out.Add((Clean "GH-ERROR $apiPath : $($r.Err)")); return $null }
    try { return ($r.Text | ConvertFrom-Json) }
    catch { $out.Add((Clean "GH-ERROR $apiPath : malformed JSON")); return $null }
}

# ---- arguments ----
if (-not $Sha -and -not $Pr) { Stop-Usage 'pass -Sha <sha> and/or -Pr <number>' }
if ($Sha -and $Sha -notmatch '^[0-9a-fA-F]{7,40}$') { Stop-Usage 'invalid -Sha (7-40 hex characters)' }
if ($Pr -and $Pr -notmatch '^[1-9][0-9]{0,8}$') { Stop-Usage 'invalid -Pr (a positive PR number)' }
$Sha = $Sha.ToLowerInvariant()
$nameRe = '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$'
if (-not $Repo) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $url = "$(& git -C (Split-Path $PSScriptRoot -Parent) remote get-url origin 2>$null)".Trim() }
    finally { $ErrorActionPreference = $prev }
    if ($url -match '([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+?)(\.git)?/?$') { $Repo = "$($Matches[1])/$($Matches[2])" }
    else { Stop-Usage 'no -Repo and the origin URL gives no owner/name' }
}
if ($Repo -notmatch $nameRe -or $Repo -match '(^|/)\.\.?(/|$)') { Stop-Usage 'invalid -Repo (owner/name)' }

$ghCmd = Get-Command 'gh' -CommandType Application, ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $ghCmd) { Write-Output 'ci-failures: gh not found on PATH'; exit 3 }
$script:gh = $ghCmd.Source

# ---- PR head / stale ----
$target = $Sha
if ($Pr) {
    $pull = Get-Json "repos/$Repo/pulls/$Pr"
    $head = ''
    if ($null -ne $pull -and $null -ne $pull.head) { $head = "$($pull.head.sha)".ToLowerInvariant() }
    if ($null -ne $pull -and $head -notmatch '^[0-9a-f]{40}$') { $out.Add('GH-ERROR PR head sha missing'); $head = '' }
    if ($head) {
        if (-not $target) { $target = $head }
        elseif (-not $head.StartsWith($target)) { $out.Add("STALE: $($target.Substring(0, [Math]::Min(12, $target.Length))) is not the PR head $($head.Substring(0, 12))") }
    }
}

# ---- check runs and failed job logs ----
if ($target) {
    $runs = Get-Json "repos/$Repo/commits/$target/check-runs?per_page=100"
    $failed = New-Object System.Collections.Generic.List[object]
    if ($null -ne $runs) {
        foreach ($run in @($runs.check_runs)) {
            if ($null -eq $run) { continue }
            $conclusion = "$($run.conclusion)"
            if (-not $conclusion) { $conclusion = '-' }
            $out.Add((Clean "$($run.name) $($run.status) $conclusion"))
            if ($conclusion -in 'failure', 'timed_out') { $failed.Add($run) }
        }
        $listed = @($runs.check_runs).Count
        $total = 0
        if ([int]::TryParse("$($runs.total_count)", [ref]$total) -and $total -gt $listed) { $out.Add("TRUNCATED: $listed of $total check runs listed (API page limit)") }
    }
    foreach ($run in $failed) {
        $id = [long]0
        if (-not [long]::TryParse("$($run.id)", [ref]$id) -or $id -le 0) { $out.Add((Clean "GH-ERROR bad job id for $($run.name)")); continue }
        $out.Add((Clean "JOB $($run.name) ($id)"))
        $log = Invoke-GhApi "repos/$Repo/actions/jobs/$id/logs"
        if (-not $log.Ok) { $out.Add((Clean "GH-ERROR job $id logs : $($log.Err)")); continue }
        $seen = @{}
        $found = 0
        $want = $false   # waiting for the first line after `Error Message:` of the last new failed test
        foreach ($rawLine in ($log.Text -split "\r?\n")) {
            $line = $rawLine -replace '^\ufeff', ''
            $line = $line -replace '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?Z ?', ''
            $line = $line -replace '\x1b\[[0-9;?]*[ -/]*[@-~]', ''
            if ($line -match '^\s+Failed (.+?) \[') {
                $want = $false
                $name = $Matches[1]
                if ($seen.ContainsKey($name)) { continue }
                $seen[$name] = $true; $found++
                $out.Add((Clean "  FAILED $name"))
                $want = 'header'
                continue
            }
            if ($line -match '^\s*Failed!\s+-') { $out.Add((Clean "  $($line.Trim())")); $want = $false; continue }
            if ($want -eq 'header' -and $line -match '^\s*Error Message:\s*(.*)$') {
                $rest = $Matches[1].Trim()
                if ($rest) { $out.Add((Clean "    $rest")); $want = $false } else { $want = 'message' }
                continue
            }
            if ($want -eq 'message' -and $line.Trim()) { $out.Add((Clean "    $($line.Trim())")); $want = $false }
        }
        if ($found -eq 0) { $out.Add('  (no failed test lines in the log)') }
    }
}

# ---- print, capped ----
if ($All -or $out.Count -le $MaxLines) { $out | ForEach-Object { Write-Output $_ } }
else {
    $out | Select-Object -First ($MaxLines - 1) | ForEach-Object { Write-Output $_ }
    Write-Output "TRUNCATED: $($out.Count - $MaxLines + 1) more line(s); rerun with -All"
}
exit 0
