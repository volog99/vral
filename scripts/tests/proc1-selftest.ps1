<#
.SYNOPSIS
  Self-test of PROC1 (stato.py show / move --chain, ledger-entry.py derived --commits and --gate-log). Everything runs on THROWAWAY dirs
  under %TEMP% (own RYZHUK_STATO_DIR, own throwaway git repo, own temp dir for the gate-log search); the real STATO.json and ledger are never touched.
  The close-task side (refusal without review naming review-pack.ps1, merge, unita, ledger line) is covered by auto1-selftest.ps1 sections C and F.
  Prints PASS/FAIL per case, "ALL PASS" and exit 0, or "FAILED n" and exit 1.
#>
$ErrorActionPreference = 'Stop'
$sessions = Join-Path $env:USERPROFILE '.claude/tools/sessions'
$stato = Join-Path $sessions 'stato.py'
$ledgerEntry = Join-Path $sessions 'ledger-entry.py'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Py([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& python -I @a 2>&1 | ForEach-Object { "$_" }); return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") } }
    finally { $ErrorActionPreference = $p }
}
function G([string]$repo, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = & git -C $repo @a 2>&1; return ($o -join "`n") } finally { $ErrorActionPreference = $p }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-proc1-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$savedStato = $env:RYZHUK_STATO_DIR
try {
    # ---- stato.py: show alias, move --chain
    $env:RYZHUK_STATO_DIR = Join-Path $tmp 'stato'
    New-Item -ItemType Directory -Path $env:RYZHUK_STATO_DIR | Out-Null
    [void](Py @($stato, 'init'))
    [void](Py @($stato, 'add', 'T1'))
    [void](Py @($stato, 'move', 'T1', 'lanciata'))
    $r = Py @($stato, 'show', 'T1')
    Check 'stato show = get' ($r.Code -eq 0 -and $r.Text -match '"stato": "lanciata"') $r.Text
    $r = Py @($stato, 'move', 'T1', 'unita')
    Check 'stato move unita without --chain from lanciata is refused (2)' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    $r = Py @($stato, 'move', 'T1', 'unita', '--chain', '--merge=abc1234', '--gate-log=g.log')
    $g = (Py @($stato, 'show', 'T1')).Text
    Check 'stato move --chain walks to unita with merge + gate_log' ($r.Code -eq 0 -and $g -match '"stato": "unita"' -and $g -match 'abc1234' -and $g -match 'g\.log') "$($r.Text) $g"
    $ev = @(Get-Content -LiteralPath (Join-Path $env:RYZHUK_STATO_DIR 'eventi.jsonl') | Where-Object { $_ -match '"T1"' })
    Check 'stato --chain logged each step (add + lanciata + 4 chain steps)' ($ev.Count -eq 6) "events=$($ev.Count)"
    $r = Py @($stato, 'move', 'T1', 'unita', '--chain')
    Check 'stato --chain from unita is refused (2)' ($r.Code -eq 2) "code=$($r.Code)"

    # ---- ledger-entry.py: derived commits and gate-log
    $repo = Join-Path $tmp 'repo'
    New-Item -ItemType Directory -Path $repo | Out-Null
    [void](G $repo @('init', '-q', '-b', 'main'))
    [void](G $repo @('config', 'user.email', 't@t')); [void](G $repo @('config', 'user.name', 't'))
    Set-Content -LiteralPath (Join-Path $repo 'a.txt') 'a'
    [void](G $repo @('add', '.')); [void](G $repo @('commit', '-qm', 'base'))
    [void](G $repo @('checkout', '-qb', 'task/X'))
    Set-Content -LiteralPath (Join-Path $repo 'b.txt') 'b'
    [void](G $repo @('add', '.')); [void](G $repo @('commit', '-qm', 'one'))
    $tip = (G $repo @('rev-parse', '--short=7', 'HEAD')).Trim()
    [void](G $repo @('checkout', '-q', 'main')); [void](G $repo @('merge', '--no-ff', '-qm', 'Merge task/X', 'task/X'))
    $merge = (G $repo @('rev-parse', '--short=7', 'HEAD')).Trim()
    $pf = Join-Path $tmp 'd.py'
    Set-Content -LiteralPath $pf -Value @"
import importlib.util
spec = importlib.util.spec_from_file_location('le', r'$ledgerEntry'); le = importlib.util.module_from_spec(spec); spec.loader.exec_module(le)
print(le.derive_commits(r'$repo', '$merge'))
try:
    le.derive_commits(r'$repo', 'deadbee')
except le.Fail as e:
    print('FAIL', e.code, e.msg)
"@
    $r = Py @($pf)
    $lines = $r.Text -split "`n"
    Check 'ledger derive_commits = commits brought by the merge' ($lines[0].Trim() -eq $tip) "got '$($lines[0])' want $tip"
    Check 'ledger derive_commits unknown merge: one-line "missing input"' ($lines[1] -match '^FAIL 2 missing input: --commits') $r.Text

    $fakeTemp = Join-Path $tmp 'temp'
    New-Item -ItemType Directory -Path $fakeTemp | Out-Null
    $pf2 = Join-Path $tmp 'g.py'
    Set-Content -LiteralPath $pf2 -Value @"
import importlib.util, tempfile
tempfile.tempdir = r'$fakeTemp'
spec = importlib.util.spec_from_file_location('le', r'$ledgerEntry'); le = importlib.util.module_from_spec(spec); spec.loader.exec_module(le)
print(le.latest_green_gate())
"@
    $r = Py @($pf2)
    Check 'ledger latest_green_gate: none -> None' ($r.Text.Trim() -eq 'None') $r.Text
    Set-Content -LiteralPath (Join-Path $fakeTemp 'ryzhuk-verify-20260101-000000.log') 'Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10'
    Start-Sleep -Milliseconds 100
    Set-Content -LiteralPath (Join-Path $fakeTemp 'ryzhuk-verify-20260102-000000.log') 'Failed!  - Failed:     2, Passed:    8, Skipped:     0, Total:    10'
    $r = Py @($pf2)
    Check 'ledger latest_green_gate skips a newer red log, picks the green one' ($r.Text.Trim() -match '20260101') $r.Text
    $r = Py @($ledgerEntry, '--id', 'X', '--title', 't', '--merge', $merge, '--repo', $repo, '--ledger', (Join-Path $tmp 'nope.md'), '--dry-run')
    Check 'ledger-entry with derived commits but no --review: one line, exit 12' ($r.Code -eq 12 -and ($r.Text -split "`n").Count -eq 1) "code=$($r.Code) $($r.Text)"
}
finally {
    $env:RYZHUK_STATO_DIR = $savedStato
    if ($tmp -and (Test-Path -LiteralPath $tmp)) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $script:fails"; exit 1
