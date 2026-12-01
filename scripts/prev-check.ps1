<#
.SYNOPSIS
  Session-start checks of the previous task session: one "OK <name>: <detail>" / "FAIL <name>: <detail>" line each;
  exit 1 on any FAIL. Read-only: it never changes the repo, the ledger or %LOCALAPPDATA%\RyzhukAssistant.

.EXAMPLE
  powershell -NoProfile -File scripts/prev-check.ps1
#>
param(
    [string]$Ledger = (Join-Path $env:USERPROFILE '.claude/tools/sessions/ledger.md'),
    [string]$Repo = (Split-Path $PSScriptRoot -Parent),
    [string]$LogDir = [IO.Path]::GetTempPath(),
    [string]$MainBranch = 'main',
    # Branches that may exist at session start; when omitted, $DefaultAllowBranch below applies.
    [string[]]$AllowBranch
)

# Branches allowed to exist at session start (a task still open from the previous session). Update when such a task is open.
$DefaultAllowBranch = @('task/003c-approved-tasks')  # long-lived owner branch (PROTOCOL §0): leave it alone
if (-not $PSBoundParameters.ContainsKey('AllowBranch')) { $AllowBranch = $DefaultAllowBranch }
$ErrorActionPreference = 'Stop'
$script:failures = 0

function Write-Check([string]$name, [bool]$ok, [string]$detail) {
    if (-not $ok) { $script:failures++ }
    Write-Output ("{0} {1}: {2}" -f $(if ($ok) { 'OK' } else { 'FAIL' }), $name, $detail)
}

function Invoke-Git([string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = @(& git -C $script:main @arguments 2>&1 | ForEach-Object { "$_" })
        return [pscustomobject]@{ Code = $LASTEXITCODE; Output = $out }
    }
    finally { $ErrorActionPreference = $previous }
}

# Always check the main checkout, also when started from a task worktree: the common dir's parent.
$script:main = $Repo
$probe = & git -C $Repo rev-parse --path-format=absolute --git-common-dir 2>$null
if ($LASTEXITCODE -ne 0 -or -not $probe) {
    Write-Check 'repo' $false "not a git repository: $Repo"
    exit 1
}
$script:main = Split-Path ("$probe".Trim()) -Parent

# a. recent history of main (info)
$log = Invoke-Git @('log', '--oneline', '-3', $MainBranch)
Write-Check 'main-log' ($log.Code -eq 0) ($log.Output -join ' | ')

# b. clean working tree of the main checkout
$status = Invoke-Git @('status', '--porcelain')
Write-Check 'tree-clean' ($status.Code -eq 0 -and $status.Output.Count -eq 0) $(if ($status.Output.Count -eq 0) { 'clean' } else { "$($status.Output.Count) changed path(s), first: $($status.Output[0])" })

# c. last ledger entry: its merge commit is an ancestor of main
$entry = ''
if (Test-Path $Ledger) {
    $blocks = @([regex]::Split((Get-Content $Ledger -Raw -Encoding UTF8), '(?m)^(?=## )') | Where-Object { $_ -match '^## ' })
    if ($blocks.Count -gt 0) { $entry = $blocks[$blocks.Count - 1] }
}
if (-not $entry) {
    Write-Check 'ledger-merge' $false "no '## ' entry in $Ledger"
    Write-Check 'gate-log' $false 'no ledger entry to read the gate log from'
}
else {
    $title = (($entry -split "`n")[0].Trim() -replace "[^ -~]+", "-")
    if ($title.Length -gt 70) { $title = $title.Substring(0, 70) }
    $m = [regex]::Match($entry, 'merge ([0-9a-f]{7,40})')
    if (-not $m.Success) {
        Write-Check 'ledger-merge' $false "no 'merge <hash>' in last entry '$title'"
    }
    else {
        $hash = $m.Groups[1].Value
        $anc = Invoke-Git @('merge-base', '--is-ancestor', $hash, $MainBranch)
        Write-Check 'ledger-merge' ($anc.Code -eq 0) "merge $hash $(if ($anc.Code -eq 0) { "is an ancestor of $MainBranch" } else { "is NOT an ancestor of $MainBranch" }) ($title)"
    }

    # d. the gate log cited in that entry exists and holds a green Passed! line
    $lm = [regex]::Match($entry, '[\w\/:.~-]*ryzhuk-verify-[\w-]+\.log')
    if (-not $lm.Success) {
        Write-Check 'gate-log' $false 'no ryzhuk-verify-*.log cited in last entry'
    }
    else {
        $logPath = Join-Path $LogDir (Split-Path $lm.Value -Leaf)
        if (-not (Test-Path $logPath)) {
            Write-Check 'gate-log' $false "$logPath not found"
        }
        else {
            $passed = @(Select-String -Path $logPath -Pattern 'Passed!.*Failed:\s+0\b' | Select-Object -First 1)
            Write-Check 'gate-log' ($passed.Count -gt 0) $(if ($passed.Count -gt 0) { "$(Split-Path $logPath -Leaf): $($passed[0].Line.Trim())" } else { "$(Split-Path $logPath -Leaf) has no 'Passed!' line with 'Failed:     0'" })
        }
    }
}

# e. no stray task/* branch
$branches = Invoke-Git @('for-each-ref', '--format=%(refname:short)', 'refs/heads/task/')
$stray = @($branches.Output | Where-Object { $_ -and $AllowBranch -notcontains $_ })
Write-Check 'no-stray-branch' ($stray.Count -eq 0) $(if ($stray.Count -eq 0) { 'none' } else { $stray -join ', ' })

# f. no leftover empty directory under .claude/worktrees (not a registered worktree)
$wtRoot = Join-Path $script:main '.claude/worktrees'
$registered = @((Invoke-Git @('worktree', 'list', '--porcelain')).Output | Where-Object { $_ -like 'worktree *' } |
        ForEach-Object { ($_ -replace '^worktree ', '').Replace('\', '/').TrimEnd('/').ToLowerInvariant() })
$empty = @()
if (Test-Path $wtRoot) {
    $empty = @(Get-ChildItem -Path $wtRoot -Directory -Force | Where-Object {
            $full = $_.FullName.Replace('\', '/').TrimEnd('/').ToLowerInvariant()
            ($registered -notcontains $full) -and -not (Get-ChildItem -Path $_.FullName -Force | Select-Object -First 1)
        } | ForEach-Object { $_.Name })
}
Write-Check 'no-empty-worktree-dir' ($empty.Count -eq 0) $(if ($empty.Count -eq 0) { 'none' } else { "empty: $($empty -join ', ')" })

if ($script:failures -gt 0) { exit 1 }
exit 0
