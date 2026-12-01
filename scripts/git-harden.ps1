# Checks (default) or applies (-Apply) git integrity hardening for one clone (GITHARD1).
# Integrity keys are set with `git config --local` only. The credential helper is read-only:
# -Apply never changes it, and no helper value or home-dir path is ever printed.
# Exit: 0 only if every line is OK or WARN; 1 on any MISSING or FAIL; 2 usage/not a repo.
param(
    [switch]$Check,
    [switch]$Apply,
    [string]$RepoPath = '.'
)
$ErrorActionPreference = 'Stop'

if ($Check -and $Apply) { Write-Host 'usage: use either -Check or -Apply'; exit 2 }

function Invoke-Git([string[]]$gitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = & git -C $RepoPath @gitArgs 2>$null } finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Lines = @($out | ForEach-Object { "$_" }) }
}

$inside = Invoke-Git @('rev-parse', '--is-inside-work-tree')
if ($inside.Code -ne 0) { Write-Host 'not a git repository'; exit 2 }

$keys = @('transfer.fsckObjects', 'fetch.fsckObjects', 'receive.fsckObjects')

function Test-Key([string]$key) {
    $r = Invoke-Git @('config', '--bool', '--get', $key)
    return (($r.Code -eq 0) -and ($r.Lines.Count -ge 1) -and ($r.Lines[0].Trim() -eq 'true'))
}

if ($Apply) {
    foreach ($k in $keys) {
        if (-not (Test-Key $k)) {
            $s = Invoke-Git @('config', '--local', $k, 'true')
            if ($s.Code -ne 0) { Write-Host "FAIL SET $k" } else { Write-Host "SET $k" }
        }
    }
}

$bad = 0
foreach ($k in $keys) {
    if (Test-Key $k) { Write-Host "OK $k" } else { Write-Host "MISSING $k"; $bad++ }
}

# Credential helper: read-only classification of the effective values.
$h = Invoke-Git @('config', '--get-regexp', '^credential\..*helper$')
$plain = $false
$gcm = $false
foreach ($v in $h.Lines) {
    # "<key> <value>": classify the value only (url-scoped credential.<url>.helper included)
    $t = ($v -replace '^\S+\s*', '').Trim()
    if (($t -eq 'store') -or $t.StartsWith('store ') -or ($t -match '(^|[\s/\\!])(git-)?credential-store(\.exe)?(\s|$)')) { $plain = $true }
    if (($t -eq 'manager') -or ($t -eq 'manager-core') -or $t.StartsWith('manager ') -or $t.StartsWith('manager-core ')) { $gcm = $true }
}
if ($plain) { Write-Host 'FAIL PLAINTEXT HELPER'; $bad++ }
elseif (-not $gcm) { Write-Host 'WARN NO GCM' }
else { Write-Host 'OK GCM' }

# Plaintext credentials file: existence test only, never opened or printed.
$homeDir = $env:USERPROFILE
if ([string]::IsNullOrEmpty($homeDir)) { $homeDir = $env:HOME }
if (-not [string]::IsNullOrEmpty($homeDir)) {
    $f1 = Test-Path -LiteralPath (Join-Path $homeDir '.git-credentials') -PathType Leaf
    $f2 = Test-Path -LiteralPath (Join-Path (Join-Path (Join-Path $homeDir '.config') 'git') 'credentials') -PathType Leaf
    if ($f1 -or $f2) { Write-Host 'WARN PLAINTEXT FILE' }
}

if ($bad -gt 0) { exit 1 }
exit 0
