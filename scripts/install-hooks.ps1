# Installs the repository git hooks (pre-commit: gitleaks secret scan; commit-msg: `Task: <ID>` trailer)
# into the shared hooks directory, so they apply to the main checkout and all worktrees.
# Refuses to overwrite an existing different hook unless -Force is given.
param([switch]$Force)
$ErrorActionPreference = 'Stop'

$commonDir = (git rev-parse --path-format=absolute --git-common-dir).Trim()
$hooksDir = Join-Path $commonDir 'hooks'

if (-not (Get-Command gitleaks -ErrorAction SilentlyContinue) -and
    -not (Test-Path "$env:LOCALAPPDATA\Microsoft\WinGet\Links\gitleaks.exe")) {
    throw 'gitleaks not found. Install it first: winget install --id Gitleaks.Gitleaks --exact'
}

foreach ($name in 'pre-commit', 'commit-msg') {
    $source = Join-Path $PSScriptRoot "hooks\$name"
    $target = Join-Path $hooksDir $name
    if ((Test-Path $target) -and -not $Force) {
        if ((Get-FileHash $target).Hash -eq (Get-FileHash $source).Hash) {
            Write-Output "$name hook already installed: $target"
            continue
        }
        throw "A different $name hook already exists at $target. Review it, then re-run with -Force."
    }
    # Write with LF line endings so Git for Windows' sh can run it.
    $content = (Get-Content -Raw $source) -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText($target, $content, (New-Object System.Text.UTF8Encoding($false)))
    Write-Output "Installed $name hook: $target"
}
