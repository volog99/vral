<#
.SYNOPSIS
  Mechanical check of the automations registry (scripts/rz/automazioni.toml, spec 6f). No AI.
.DESCRIPTION
  Fails when: an rz command (from the real parser) or a PowerShell script named by the daemon has no registry entry; an
  entry has no `rz` command, a wrapper has no existing script; an entry is destructive and armata without recorded
  consent (`consenso`); the panel has no Automazioni section (t-auto) fed by d.auto or no /panel/auto route.
  -Registry, -Panel and -PanelModule point the check at other files (self-test fixtures).
  Exit 0 = `AUTOMAZIONI OK`, 1 = `AUTOMAZIONI FAIL` (reasons listed), 2 = python missing or crashed.
#>
[CmdletBinding()]
param([string]$Registry = '', [string]$Panel = '', [string]$PanelModule = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$rz = Join-Path $repo 'scripts\rz'
$py = Get-Command python -ErrorAction SilentlyContinue
if (-not $py) { $py = Get-Command python3 -ErrorAction SilentlyContinue }
if (-not $py) { [Console]::Error.WriteLine('lint-automazioni: python not found'); exit 2 }
$code = @'
import sys
rz, repo, reg, page, pm = sys.argv[1:6]
sys.path.insert(0, rz)
from modules import auto
probs = auto.lint(None if reg == '-' else reg, repo, auto.cli_commands(), auto.daemon_scripts(), None if page == '-' else page, None if pm == '-' else pm)
if probs:
    print('AUTOMAZIONI FAIL')
    for p in probs:
        print('  ' + p)
    sys.exit(1)
print('AUTOMAZIONI OK')
'@
$prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
$out = @(& $py.Source -B -I -c $code $rz $repo ($(if ($Registry) { $Registry } else { '-' })) ($(if ($Panel) { $Panel } else { '-' })) ($(if ($PanelModule) { $PanelModule } else { '-' })) 2>&1)
$rc = $LASTEXITCODE
$ErrorActionPreference = $prev
$out | ForEach-Object { Write-Output "$_" }
if ($rc -eq 0 -or $rc -eq 1) { exit $rc }
exit 2
