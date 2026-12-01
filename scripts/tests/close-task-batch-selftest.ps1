#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Self-test of the process v2 stage 3 switch in scripts/close-task.ps1: -Area <area> -Reviews <files> hands the task to
  `rz batch merge <Id> <area> --reviews <files>` (python -I scripts/rz, arguments as an array, exit code passed through); -Area
  without -Reviews is exit 12; -LegacyMain keeps the current close; both together, a bad area, a bad id or a bad -Reviews path is
  exit 2 before anything runs. Works only under %TEMP%: the rz daemon is never running here (RZ_* point to a
  throwaway config and a free port), so the batch path must end with rz's own `daemon not running` exit 2; nothing is merged.
  Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
$closeTask = Join-Path $scripts 'close-task.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ctbatch-{0}-{1}" -f [string][char]0x00E9, [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Quote-Arg([string]$a) {
    if ($a -eq '') { return '""' }
    $s = [regex]::Replace($a, '(\\*)"', '$1$1\"')
    $s = [regex]::Replace($s, '(\\+)\z', '$1$1')
    return '"' + $s + '"'
}
function Run([string[]]$a) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = (@('-NoProfile', '-File', $closeTask) + @($a) | ForEach-Object { if ($_ -like '-*' -and $_ -notlike '* *') { $_ } else { Quote-Arg $_ } }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8; $psi.StandardErrorEncoding = [Text.Encoding]::UTF8
    $psi.EnvironmentVariables['RZ_CONFIG'] = $cfg; $psi.EnvironmentVariables['RZ_DATA'] = $data; $psi.EnvironmentVariables['RZ_PORT'] = [string]$port
    $psi.EnvironmentVariables['RYZHUK_SELFTEST'] = '1'
    $proc = [Diagnostics.Process]::Start($psi)
    $o = $proc.StandardOutput.ReadToEndAsync(); $e = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(120000)) { try { $proc.Kill() } catch { }; $code = -999 } else { $code = $proc.ExitCode }
    $text = ($o.Result + "`n" + $e.Result).Trim()
    $proc.Dispose()
    [pscustomobject]@{ Code = $code; Text = $text }
}
try {
    $data = Join-Path $tmp 'data'
    New-Item -ItemType Directory -Force -Path $data | Out-Null
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0); $l.Start(); $port = $l.LocalEndpoint.Port; $l.Stop()
    $cfg = Join-Path $tmp 'rz.toml'
    [IO.File]::WriteAllText($cfg, ("data_dir = '{0}'`nport = {1}`nmodules = []`n" -f $data, $port), (New-Object Text.UTF8Encoding($false)))

    $rev = Join-Path $tmp ("review-BT1-revisore-{0}.md" -f [string][char]0x00E9)
    [IO.File]::WriteAllText($rev, "Verdict: APPROVE`r`nHead: $('0' * 40)`r`n", (New-Object Text.UTF8Encoding($true)))
    foreach ($badName in @('review-BT2-x.md', 'review-BT1.md', 'review-BT1-revisore-codice.prompt.md', 'notes.md', 'review-bt1-x.md', 'revisore-sicurezza.md')) {
        $bad = Join-Path $tmp $badName
        [IO.File]::WriteAllText($bad, "Verdict: APPROVE`r`n", (New-Object Text.UTF8Encoding($false)))
        $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', ($rev + ',' + $bad))
        Check ("batch-review-name: {0} is exit 12 before rz (reviews are review-<Id>-<reviewer>.md)" -f $badName) ($r.Code -eq 12 -and $r.Text.Contains('review-BT1-<reviewer>.md') -and -not $r.Text.Contains('rz daemon')) "code=$($r.Code) $($r.Text)"
    }
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', $rev)
    Check 'batch-path: -Area -Reviews hands over to rz batch merge (daemon down here: rz exit 2)' ($r.Code -eq 2 -and $r.Text.Contains('rz daemon not running')) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', ($rev + ',' + $rev))
    Check 'batch-path: comma-separated -Reviews reach rz' ($r.Code -eq 2 -and $r.Text.Contains('rz daemon not running')) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script')
    Check 'batch-no-review: -Area without -Reviews is exit 12 before rz' ($r.Code -eq 12 -and $r.Text.Contains('STOP 12 no review') -and -not $r.Text.Contains('rz daemon')) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', ' , ')
    Check 'batch-blank-review: -Reviews of blanks is exit 12' ($r.Code -eq 12) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', ($rev + ',--help'))
    Check 'batch-review-dash: a -Reviews path starting with - is exit 2 (no rz option injection)' ($r.Code -eq 2 -and $r.Text.Contains('bad -Reviews path')) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-Reviews', ((1..11 | ForEach-Object { $rev }) -join ','))
    Check 'batch-review-many: 11 -Reviews files is exit 2' ($r.Code -eq 2 -and $r.Text.Contains('at most 10')) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-LegacyMain')
    Check 'both-flags: -Area with -LegacyMain is exit 2' ($r.Code -eq 2 -and $r.Text.Contains('-LegacyMain')) "code=$($r.Code) $($r.Text)"
    # (a NUL cannot cross a Windows command line; the in-process NUL case is in scripts/rz/tests/test_gate.py)
    foreach ($bad in @('main', 'script;calc', '..\script', 'SCRIPT', ('x' * 300), ('scr' + [char]0x00EF + 'pt'))) {
        $r = Run @('-Id', 'BT1', '-Area', $bad)
        Check ("bad-area: {0} is exit 2" -f ($bad.Substring(0, [Math]::Min(12, $bad.Length)) -replace '[^\x20-\x7e]', '?')) ($r.Code -eq 2 -and $r.Text.Contains('STOP 2 usage: bad -Area')) "code=$($r.Code) $($r.Text)"
    }
    foreach ($badId in @('', '..', 'a b', 'x&calc', ('T' * 80), ([string][char]0x00E9))) {
        $r = Run @('-Id', $badId, '-Area', 'script')
        Check ("bad-id: '{0}' is exit 2 before rz" -f ($badId.Substring(0, [Math]::Min(12, $badId.Length)) -replace '[^\x20-\x7e]', '?')) ($r.Code -eq 2 -and $r.Text.Contains('STOP 2 usage: bad -Id')) "code=$($r.Code) $($r.Text)"
    }
    $r = Run @('-Id', 'BT1', '-Area', 'script', '-DryRun')
    Check 'batch-dryrun: -DryRun with -Area is refused (use rz batch close --dry-run)' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    $r = Run @('-Id', 'NOSUCHTASK', '-LegacyMain', '-Repo', (Join-Path $tmp 'no such repo'))
    Check 'legacy-path: -LegacyMain runs the current closer (its own -Repo usage error, exit 2, no rz)' ($r.Code -eq 2 -and -not $r.Text.Contains('rz daemon')) "code=$($r.Code) $($r.Text)"
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
