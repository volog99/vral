# Self-test for instructions-log.ps1 (SETTINGS2 row 26): feeds InstructionsLoaded payloads to the hook. Logs go to files
# under a throwaway %TEMP% dir (hook -LogFile, env RYZHUK_INSTRUCTIONS_LOG, or TMP/TEMP pointed at the throwaway dir);
# nothing is written into the repo. Prints PASS/FAIL per case, exit 1 on any FAIL.
$ErrorActionPreference = 'Stop'
$hook = Join-Path $PSScriptRoot 'instructions-log.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-instructions-log-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
# $envPairs: hashtable of env vars for the child; $rawBytes overrides $raw.
function Run([string]$raw, [string]$hookArgs = '', [hashtable]$envPairs = @{}, [byte[]]$rawBytes = $null) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', ("-NoProfile -File `"$hook`" $hookArgs")
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.StandardErrorEncoding = $utf8
    $psi.EnvironmentVariables.Remove('RYZHUK_INSTRUCTIONS_LOG')
    foreach ($k in $envPairs.Keys) { $psi.EnvironmentVariables[$k] = [string]$envPairs[$k] }
    $proc = [System.Diagnostics.Process]::Start($psi)
    [byte[]]$bytes = $utf8.GetBytes($raw)
    if ($null -ne $rawBytes) { $bytes = $rawBytes }
    try { if ($bytes.Length -gt 0) { $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length) } } catch { } finally { $proc.StandardInput.Close() }
    $err = $proc.StandardError.ReadToEnd()
    $out = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    [pscustomobject]@{ Code = $proc.ExitCode; Text = ($err + $out).Trim() }
}
function Payload([string]$path, [string]$reason = 'path_glob_match', [string]$agent = '') {
    $p = [ordered]@{ hook_event_name = 'InstructionsLoaded'; session_id = 's1'; file_path = $path; memory_type = 'Project'; load_reason = $reason }
    if ($agent) { $p.agent_type = $agent }
    $p | ConvertTo-Json -Compress
}
function LogLines([string]$file) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return @() }
    return @([IO.File]::ReadAllLines($file, $utf8) | Where-Object { $_ -ne '' })
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $log = Join-Path $tmp ('log ' + [char]0xE8 + '\instr.log')
    $la = "-LogFile `"$log`""

    $r = Run (Payload 'C:/repo/.claude/rules/csharp.md' 'path_glob_match' 'implementatore-dotnet') $la
    $l = @(LogLines $log)
    Check 'rules file logged with reason, type and agent' ($r.Code -eq 0 -and $l.Count -eq 1 -and $l[0] -like "*`tpath_glob_match`tProject`timplementatore-dotnet`t.claude/rules/csharp.md") ("code=$($r.Code) lines=$($l -join '|')")

    $r = Run (Payload 'C:\repo\.claude\rules\panel-js.md' 'session_start') $la
    $l = @(LogLines $log)
    Check 'windows path normalized, missing agent is -' ($r.Code -eq 0 -and $l.Count -eq 2 -and $l[1] -like "*`tsession_start`tProject`t-`t.claude/rules/panel-js.md") ($l -join '|')

    $r = Run (Payload 'C:/repo/CLAUDE.md' 'session_start') $la
    Check 'non-rules instruction file not logged' ($r.Code -eq 0 -and (LogLines $log).Count -eq 2) ("code=$($r.Code)")

    $r = Run (Payload 'C:/repo/.claude/rules/csharp.md') $la
    $r2 = Run (Payload 'C:/repo/.claude/rules/csharp.md') $la
    Check 'hostile duplicate payload: each load logged, exit 0' ($r.Code -eq 0 -and $r2.Code -eq 0 -and (LogLines $log).Count -eq 4)

    $r = Run '{"hook_event_name":"InstructionsLoaded","file_path":' $la
    Check 'hostile malformed json: exit 0, nothing logged' ($r.Code -eq 0 -and (LogLines $log).Count -eq 4) ("code=$($r.Code)")

    $r = Run '' $la
    Check 'hostile empty stdin: exit 0' ($r.Code -eq 0 -and (LogLines $log).Count -eq 4)

    $big = '{"file_path":".claude/rules/x.md","pad":"' + ('a' * (2MB)) + '"}'
    $r = Run $big $la
    Check 'hostile oversize input: exit 0, nothing logged' ($r.Code -eq 0 -and (LogLines $log).Count -eq 4) ("code=$($r.Code)")

    $r = Run ('{"file_path":12,"load_reason":"include"}') $la
    Check 'hostile non-string file_path: exit 0, nothing logged' ($r.Code -eq 0 -and (LogLines $log).Count -eq 4)

    $r = Run (Payload ('C:/r/.claude/rules/a' + [char]0 + "b`r`nFAKE`tline.md") 'path_glob_match') $la
    $l = @(LogLines $log)
    Check 'hostile control chars and NUL in path stay on one line' ($r.Code -eq 0 -and $l.Count -eq 5 -and $l[4] -notmatch '[\x00-\x08\x0B\x0C\x0E-\x1F]' -and ($l[4] -split "`t").Count -eq 5) ($l -join '|')

    $r = Run (Payload 'C:/r/.claude/rules/x.md') "-LogFile `"$tmp`""
    Check 'hostile unwritable log path (a directory): exit 0' ($r.Code -eq 0) ("code=$($r.Code) $($r.Text)")

    $r = Run (Payload 'C:/r/.claude/rules/x.md') '-Bogus 1'
    Check 'hostile unknown argument: exit 0 (a logger never blocks)' ($r.Code -eq 0) ("code=$($r.Code)")

    $envLog = Join-Path $tmp 'env.log'
    $r = Run (Payload 'C:/r/.claude/rules/x.md') '' @{ RYZHUK_INSTRUCTIONS_LOG = $envLog }
    Check 'env RYZHUK_INSTRUCTIONS_LOG honoured' ($r.Code -eq 0 -and (LogLines $envLog).Count -eq 1)

    $fakeTemp = Join-Path $tmp 'faketemp'
    New-Item -ItemType Directory -Force -Path $fakeTemp | Out-Null
    $r = Run (Payload 'C:/r/.claude/rules/x.md') '' @{ TMP = $fakeTemp; TEMP = $fakeTemp; TMPDIR = $fakeTemp }
    Check 'production default logs under the OS temp dir' ($r.Code -eq 0 -and (LogLines (Join-Path $fakeTemp 'ryzhuk-instructions-loaded.log')).Count -eq 1) ("code=$($r.Code)")
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}
if ($script:bad -gt 0) { Write-Output "instructions-log selftest: $($script:bad) FAIL"; exit 1 }
Write-Output 'instructions-log selftest: all PASS'
exit 0
