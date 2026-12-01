# Self-test for scripts/lint-agents.ps1 (ORDINE2AT): the no-argument run must check the default .claude/agents folder.
# Works on a throwaway copy of the repo layout under %TEMP% (the script resolves its default from its own location).
# Prints PASS/FAIL per case, exit 1 on any FAIL.
$repoRoot = Split-Path -Parent $PSScriptRoot | Split-Path -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-lint-agents-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function RunLint([string]$scriptPath) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$scriptPath`""
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.StandardInput.Close()
    $o = $p.StandardOutput.ReadToEnd(); $e = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Text = ($o + $e).Trim() }
}
function NewLayout([string]$name) {
    $root = Join-Path $tmp $name
    New-Item -ItemType Directory -Force -Path (Join-Path $root 'scripts'), (Join-Path $root '.claude') | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot 'scripts/lint-agents.ps1') -Destination (Join-Path $root 'scripts/lint-agents.ps1')
    foreach ($d in @('agents', 'rules', 'skills')) {
        Copy-Item -LiteralPath (Join-Path $repoRoot ".claude/$d") -Destination (Join-Path $root ".claude/$d") -Recurse
    }
    $root
}
try {
    # --- clean copy: the default folder is checked and passes
    $good = NewLayout 'good'
    $r = RunLint (Join-Path $good 'scripts/lint-agents.ps1')
    Check 'no args on a clean copy: AGENTS OK, exit 0' ($r.Code -eq 0 -and $r.Text -match 'AGENTS OK') "exit=$($r.Code) $($r.Text)"

    # --- one bad agent file in the default folder: the no-arg run must fail (red if the default path is broken)
    $badRoot = NewLayout 'bad'
    [IO.File]::WriteAllText((Join-Path $badRoot '.claude/agents/zz-bad.md'), "no frontmatter here`n")
    $r = RunLint (Join-Path $badRoot 'scripts/lint-agents.ps1')
    Check 'no args with one bad agent file: fails (exit 1)' ($r.Code -eq 1) "exit=$($r.Code) $($r.Text)"
    Check 'no args with one bad agent file: names the bad file' ($r.Text -match 'zz-bad') $r.Text

    # --- missing default folder: usage error, never a silent pass
    $none = NewLayout 'none'
    Remove-Item -LiteralPath (Join-Path $none '.claude/agents') -Recurse -Force
    $r = RunLint (Join-Path $none 'scripts/lint-agents.ps1')
    Check 'no args without .claude/agents: exit 2' ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:bad) { Write-Output "SELFTEST FAIL ($script:bad)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
