# Self-test for stop-gate.ps1 (HOOK1): feeds Stop payloads to the hook against throwaway git repos and transcripts under %TEMP%.
# The real log, profile, data dir and every other worktree are never touched (logs go to -LogFile / env under %TEMP%).
# -HookPath overrides the script under test (used to show the red run with a stub). Prints PASS/FAIL per case, exit 1 on any FAIL.
param([string]$HookPath = '')
$hook = if ($HookPath) { $HookPath } else { Join-Path $PSScriptRoot 'stop-gate.ps1' }
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-stop-gate-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$accent = 'caf' + [char]0xE9 + [char]0x2615

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Invoke-Git([string]$dir, [string[]]$gitArgs) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $null = & git -C $dir -c user.name=selftest -c user.email=selftest@example.invalid -c commit.gpgsign=false @gitArgs 2>$null } finally { $ErrorActionPreference = $old }
}
# repo with main + one commit; optional task branch with files (committed, or left uncommitted/untracked)
function New-Repo([string]$dir, [string]$branch, [string[]]$files, [string]$mode = 'commit') {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Invoke-Git $dir @('init', '-q', '-b', 'main')
    [IO.File]::WriteAllText((Join-Path $dir 'README.md'), "base`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $dir 'src-seed.txt'), "seed`n", $utf8)
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $dir 'src\Existing.cs'), "class A {}`n", $utf8)
    Invoke-Git $dir @('add', '-A'); Invoke-Git $dir @('commit', '-q', '-m', 'base')
    if ($branch -ne 'main') { Invoke-Git $dir @('checkout', '-q', '-b', $branch) }
    foreach ($f in $files) {
        $p = Join-Path $dir $f
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $p) | Out-Null
        [IO.File]::WriteAllText($p, "x $f`n", $utf8)
    }
    if ($mode -eq 'commit' -and $files.Count -gt 0) { Invoke-Git $dir @('add', '-A'); Invoke-Git $dir @('commit', '-q', '-m', 'task') }
}
function Run([string]$raw, [string]$hookArgs = '', [hashtable]$envs = @{}, [byte[]]$rawBytes = $null) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', ("-NoProfile -File `"$hook`" $hookArgs")
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.StandardErrorEncoding = $utf8
    foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = $envs[$k] }
    $proc = [System.Diagnostics.Process]::Start($psi)
    [byte[]]$bytes = $utf8.GetBytes($raw)
    if ($null -ne $rawBytes) { $bytes = $rawBytes }
    try { if ($bytes.Length -gt 0) { $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length) } } catch { } finally { $proc.StandardInput.Close() }
    $err = $proc.StandardError.ReadToEnd()
    $null = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    [pscustomobject]@{ Code = $proc.ExitCode; Text = $err.Trim() }
}
$log = Join-Path $tmp 'log dir\gate.log'
function Payload([string]$cwd, [string]$transcript, $active = $false) {
    @{ hook_event_name = 'Stop'; session_id = 's1'; cwd = $cwd; transcript_path = $transcript; stop_hook_active = $active } | ConvertTo-Json -Compress
}
function Go([string]$raw) { Run $raw "-LogFile `"$log`"" }
# transcript in the real Claude Code shape: per call one assistant line with a tool_use block and one user line with its tool_result block.
$VCMD = 'powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore'
function Pair([string]$id, [string]$cmd, $result, [string]$tool = 'Bash') {
    $inp = if ($tool -eq 'Bash' -or $tool -eq 'PowerShell') { @{ command = $cmd } } else { @{ pattern = $cmd } }    # Grep/Read/Task/MCP calls carry no `command`
    $use = @{ type = 'assistant'; message = @{ role = 'assistant'; content = @(@{ type = 'tool_use'; id = $id; name = $tool; input = $inp }) } } | ConvertTo-Json -Compress -Depth 8
    $res = @{ type = 'user'; message = @{ role = 'user'; content = @(@{ type = 'tool_result'; tool_use_id = $id; content = $result }) } } | ConvertTo-Json -Compress -Depth 8
    @($use, $res)
}
# calls: array of @(command, result-text); UTF-8 without BOM unless asked
function TrMix([string]$name, $calls, [string]$eol = "`n", [bool]$bom = $false, [byte[]]$extra = $null) {
    $p = Join-Path $tmp $name
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $p) | Out-Null
    $all = New-Object System.Collections.Generic.List[string]
    $n = 0
    foreach ($c in $calls) { $n++; $tool = if ($c.Count -gt 2) { [string]$c[2] } else { 'Bash' }; foreach ($l in (Pair "toolu_$n" $c[0] $c[1] $tool)) { $all.Add($l) } }
    $body = $all -join $eol
    $b = $utf8.GetBytes($body + $eol)
    if ($bom) { $b = [byte[]](0xEF, 0xBB, 0xBF) + $b }
    if ($null -ne $extra) { $b = $b + $extra }
    [IO.File]::WriteAllBytes($p, $b)
    $p
}
# every entry is the output of a verify.ps1 run
function Tr([string]$name, [string[]]$lines, [string]$eol = "`n", [bool]$bom = $false, [byte[]]$extra = $null) {
    TrMix $name @($lines | ForEach-Object { , @($VCMD, $_) }) $eol $bom $extra
}
function PairBytes([string]$id, [string]$result) { $utf8.GetBytes(((Pair $id $VCMD $result) -join "`n") + "`n") }
$PASSL = 'TEST PASS'
$FAILL = 'TEST FAIL (12s)'

try {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $log) | Out-Null
    $repo = Join-Path $tmp "task-repo $accent"                # non-ASCII cwd, branch task/x, src change committed
    New-Repo $repo 'task/x' @('src\New.cs')
    $repoDocs = Join-Path $tmp 'docs-repo'; New-Repo $repoDocs 'task/docs' @('docs\a.md')
    $repoMain = Join-Path $tmp 'main-repo'; New-Repo $repoMain 'main' @()
    [IO.File]::WriteAllText((Join-Path $repoMain 'src\Existing.cs'), "class B {}`n", $utf8)
    $repoFeat = Join-Path $tmp 'feat-repo'; New-Repo $repoFeat 'feature/x' @('src\New.cs')
    $repoUntr = Join-Path $tmp 'untracked-repo'; New-Repo $repoUntr 'task/u' @('tests\NewTests.cs') 'untracked'
    $repoDirty = Join-Path $tmp 'dirty-repo'; New-Repo $repoDirty 'task/d' @()
    [IO.File]::WriteAllText((Join-Path $repoDirty 'src\Existing.cs'), "class C {}`n", $utf8)
    $repoAnd = Join-Path $tmp 'android-repo'; New-Repo $repoAnd 'task/a' @('android\app\Main.kt')
    $repoEvil = Join-Path $tmp 'evil-repo'; New-Repo $repoEvil ('task/' + $accent) @('src\New.cs')

    $tFail = Tr 'tr\fail.jsonl' @('hello', $FAILL)
    $tPassFail = Tr 'tr\pass-fail.jsonl' @($PASSL, 'edit', $FAILL)
    $tFailPass = Tr 'tr\fail-pass.jsonl' @($FAILL, 'fix', $PASSL)
    $tNone = Tr 'tr\none.jsonl' @('hello', 'no verify here')

    # --- 2. loop guard, fail-open on unreadable input
    $r = Go (Payload $repo $tFail $true)
    Check 'loop-guard: stop_hook_active true allows a failing transcript' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    $r = Go ((Payload $repo $tFail).Replace('"stop_hook_active":false', '"stop_hook_active":"true"'))
    Check 'loop-guard: stop_hook_active as string "true"' ($r.Code -eq 0) "exit=$($r.Code)"
    Check 'empty-stdin allows' ((Go '').Code -eq 0)
    Check 'bad-json allows' ((Go 'not json {').Code -eq 0)
    Check 'json-array allows' ((Go '[1,2,3]').Code -eq 0)
    Check 'no-transcript: path does not exist allows' ((Go (Payload $repo (Join-Path $tmp 'nope.jsonl'))).Code -eq 0)
    Check 'no-transcript: transcript_path absent allows' ((Go (@{ cwd = $repo } | ConvertTo-Json -Compress)).Code -eq 0)
    Check 'no-transcript: transcript_path is a directory allows' ((Go (Payload $repo $tmp)).Code -eq 0)
    Check 'no-cwd: cwd absent allows' ((Go (@{ transcript_path = $tFail } | ConvertTo-Json -Compress)).Code -eq 0)
    Check 'cwd-missing: cwd does not exist allows' ((Go (Payload (Join-Path $tmp 'nowhere') $tFail)).Code -eq 0)
    Check 'cwd not a git repo allows' ((Go (Payload $tmp $tFail)).Code -eq 0)
    Check 'cwd with NUL allows' ((Go (Payload ($repo + [char]0 + 'x') $tFail)).Code -eq 0)
    Check 'cwd of wrong type (number) allows' ((Go '{"cwd":5,"transcript_path":"x"}').Code -eq 0)

    # --- the contract: last result decides
    $r = Go (Payload $repo $tPassFail)
    Check 'PASS then later FAIL blocks (exit 2)' ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
    Check 'block message gives the reason and carries no pass/fail marker words' ($r.Text -match '(?i)failure' -and $r.Text -notmatch 'TEST PASS|GATE SKIP|TEST FAIL|BUILD FAIL') $r.Text
    Check 'FAIL then later PASS allows' ((Go (Payload $repo $tFailPass)).Code -eq 0)
    Check 'FAIL only blocks' ((Go (Payload $repo $tFail)).Code -eq 2)
    Check 'BUILD FAIL blocks' ((Go (Payload $repo (Tr 'tr\build.jsonl' @($PASSL, 'BUILD FAIL (7s): 3 errors, 0 warnings')))).Code -eq 2)
    Check 'GATE SKIP counts as a pass after a FAIL' ((Go (Payload $repo (Tr 'tr\skip.jsonl' @($FAILL, 'GATE SKIP: tree abc already gated')))).Code -eq 0)
    Check 'TEST PASS fast counts as a pass' ((Go (Payload $repo (Tr 'tr\fast.jsonl' @($FAILL, 'TEST PASS fast')))).Code -eq 0)
    Check 'code changed and never verified blocks' ((Go (Payload $repo $tNone)).Code -eq 2)
    Check 'empty transcript with code changed blocks' ((Go (Payload $repo (Tr 'tr\empty.jsonl' @()))).Code -eq 2)

    # --- activation: branch + changed areas
    Check 'main branch allows a failing transcript' ((Go (Payload $repoMain $tFail)).Code -eq 0)
    Check 'branch not task/ (feature/x) allows' ((Go (Payload $repoFeat $tFail)).Code -eq 0)
    Check 'task branch touching only docs allows' ((Go (Payload $repoDocs $tFail)).Code -eq 0)
    Check 'task branch with untracked tests/ file blocks' ((Go (Payload $repoUntr $tFail)).Code -eq 2)
    Check 'task branch with uncommitted src/ edit blocks' ((Go (Payload $repoDirty $tFail)).Code -eq 2)
    Check 'task branch touching android/ blocks' ((Go (Payload $repoAnd $tFail)).Code -eq 2)
    $repoBatch = Join-Path $tmp 'batch-repo'; New-Repo $repoBatch 'batch/backend' @('src\New.cs')
    Check 'batch/backend branch with a failing transcript blocks like task/x' ((Go (Payload $repoBatch $tFail)).Code -eq 2)
    $repoBatchDocs = Join-Path $tmp 'batch-docs-repo'; New-Repo $repoBatchDocs 'batch/docs' @('docs\a.md')
    Check 'batch branch touching only docs allows' ((Go (Payload $repoBatchDocs $tFail)).Code -eq 0)
    Check 'subdirectory of the worktree as cwd still blocks' ((Go (Payload (Join-Path $repo 'src') $tFail)).Code -eq 2)
    Check 'custom -Base that does not exist allows (no merge base)' ((Run (Payload $repo $tFail) "-Base nosuchbranch -LogFile `"$log`"").Code -eq 0)

    # --- 3. hostile transcript / payload
    Check 'hostile: FAIL mention without the (12s) form passes' ((Go (Payload $repo (Tr 'tr\mention.jsonl' @($PASSL, 'the TEST FAIL case is explained here', 'BUILD FAIL: reason', 'TEST FAIL (12 s)', 'TEST FAIL (s)')))).Code -eq 0)
    $dupActive = '{"stop_hook_active":false,"stop_hook_active":true,"cwd":' + (ConvertTo-Json $repo -Compress) + ',"transcript_path":' + (ConvertTo-Json $tFail -Compress) + '}'
    Check 'hostile: duplicate stop_hook_active key is ambiguous, allows' ((Go $dupActive).Code -eq 0)
    $dupCwd = '{"cwd":' + (ConvertTo-Json $repo -Compress) + ',"cwd":' + (ConvertTo-Json $repoMain -Compress) + ',"transcript_path":' + (ConvertTo-Json $tFail -Compress) + '}'
    Check 'hostile: duplicate cwd key allows' ((Go $dupCwd).Code -eq 0)
    # oversize: only the newest 8 MB count. PASS at the head, 9 MB of filler -> the tail has no pass -> code changed and unverified -> block
    $pad = New-Object byte[] (9MB); for ($i = 0; $i -lt $pad.Length; $i++) { $pad[$i] = 0x78 }
    $bigA = Tr 'tr\big-a.jsonl' @($PASSL) "`n" $false $pad
    Check 'oversize transcript (>8 MB): tail only, an old PASS in the head does not count' ((Go (Payload $repo $bigA)).Code -eq 2)
    # FAIL in the head (outside the tail), PASS in the tail -> allow
    $bigB = Tr 'tr\big-b.jsonl' @($FAILL) "`n" $false ($pad + $utf8.GetBytes("`n") + (PairBytes 'tb' $PASSL))
    Check 'oversize transcript: old FAIL in the head is ignored, PASS in the tail allows' ((Go (Payload $repo $bigB)).Code -eq 0)
    $bigC = Tr 'tr\big-c.jsonl' @($PASSL) "`n" $false ($pad + $utf8.GetBytes("`n") + (PairBytes 'tc' $FAILL))
    Check 'oversize transcript: FAIL in the tail blocks' ((Go (Payload $repo $bigC)).Code -eq 2)
    $long = Tr 'tr\longline.jsonl' @($PASSL) "`n" $false (PairBytes 'tl' (('y' * 5MB) + "`n" + $FAILL))
    Check 'one very long line (5 MB) with FAIL at a line start blocks' ((Go (Payload $repo $long)).Code -eq 2)
    Check 'oversize stdin payload (>8 MB) allows' ((Go ('{"cwd":"' + ('x' * 9MB) + '"}')).Code -eq 0)
    $nul = [byte[]](0, 0, 0)
    Check 'NUL bytes after a FAIL still block' ((Go (Payload $repo (Tr 'tr\nul1.jsonl' @($PASSL, $FAILL) "`n" $false $nul))).Code -eq 2)
    Check 'NUL bytes between PASS and FAIL still block' ((Go (Payload $repo (Tr 'tr\nul2.jsonl' @($PASSL, "x`0y", $FAILL)))).Code -eq 2)
    Check 'NUL inside the FAIL marker is not a FAIL' ((Go (Payload $repo (Tr 'tr\nul3.jsonl' @($PASSL, "TEST F`0AIL (5s)")))).Code -eq 0)
    $badUtf = $utf8.GetBytes(((Pair 'zz' $VCMD 'x')[0]) + "`n" + '{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"zz","content":"') + [byte[]](0xFF, 0xFE, 0x20) + $utf8.GetBytes('\n' + $FAILL + '"}]}}' + "`n")
    Check 'invalid UTF-8 bytes in transcript do not break the verdict' ((Go (Payload $repo (Tr 'tr\badutf.jsonl' @($PASSL) "`n" $false $badUtf))).Code -eq 2)
    Check 'garbage (non-JSON) lines are skipped, the verdict comes from the parsed lines' ((Go (Payload $repo (Tr 'tr\garbage.jsonl' @($PASSL) "`n" $false $utf8.GetBytes("not json {{{ TEST FAIL (9s)`n")))).Code -eq 0)

    # --- 3b. HOOK1-fix1 finding 2: only verify.ps1 results count; markers must start a line; BUILD PASS clears BUILD FAIL
    $GREP = 'grep -h "TEST PASS" scripts/verify.ps1'
    Check 'grep of verify.ps1 source printing a literal TEST PASS after a FAIL still blocks' ((Go (Payload $repo (TrMix 'tr\grep1.jsonl' @(@($VCMD, $FAILL), @($GREP, "TEST PASS`nTEST PASS fast"))))).Code -eq 2)
    Check 'cat of verify.ps1 source printing a literal GATE SKIP after a FAIL still blocks' ((Go (Payload $repo (TrMix 'tr\grep2.jsonl' @(@($VCMD, $FAILL), @('cat scripts/verify.ps1', "GATE SKIP: tree x already gated"))))).Code -eq 2)
    Check 'echo of a pass marker after a FAIL still blocks' ((Go (Payload $repo (TrMix 'tr\echo.jsonl' @(@($VCMD, $FAILL), @('echo "TEST PASS"', 'TEST PASS'))))).Code -eq 2)
    Check 'pass marker mid-line (not at a line start) after a FAIL still blocks' ((Go (Payload $repo (Tr 'tr\mid1.jsonl' @($FAILL, 'x TEST PASS')))).Code -eq 2)
    Check 'fail marker mid-line (not at a line start) after a PASS is ignored' ((Go (Payload $repo (Tr 'tr\mid2.jsonl' @($PASSL, 'see TEST FAIL (12s) in the log')))).Code -eq 0)
    Check 'multi-line result: PASS then FAIL on later line blocks' ((Go (Payload $repo (Tr 'tr\ml1.jsonl' @("BUILD PASS (8s): 0 errors, 0 warnings`nTEST PASS`nTEST FAIL (3s)")))).Code -eq 2)
    Check 'multi-line result: FAIL then PASS on later line allows' ((Go (Payload $repo (Tr 'tr\ml2.jsonl' @("TEST FAIL (3s)`nTEST PASS")))).Code -eq 0)
    Check 'BUILD FAIL then BUILD PASS (no test fail) allows' ((Go (Payload $repo (Tr 'tr\bfbp.jsonl' @($PASSL, 'BUILD FAIL (7s): 3 errors, 0 warnings', 'BUILD PASS (8s): 0 errors, 0 warnings')))).Code -eq 0)
    Check 'BUILD FAIL then BUILD PASS then TEST FAIL blocks' ((Go (Payload $repo (Tr 'tr\bfbpf.jsonl' @($PASSL, 'BUILD FAIL (7s): 3 errors, 0 warnings', 'BUILD PASS (8s): 0 errors, 0 warnings', $FAILL)))).Code -eq 2)
    Check 'TEST FAIL then BUILD PASS (build stage only) still blocks' ((Go (Payload $repo (Tr 'tr\fbp.jsonl' @($PASSL, $FAILL, 'BUILD PASS (8s): 0 errors, 0 warnings')))).Code -eq 2)
    Check 'BUILD PASS alone (no test pass ever) with code changed blocks' ((Go (Payload $repo (Tr 'tr\bponly.jsonl' @('BUILD PASS (8s): 0 errors, 0 warnings')))).Code -eq 2)
    Check 'result content as an array of text blocks is read' ((Go (Payload $repo (TrMix 'tr\arr.jsonl' @(@($VCMD, $PASSL), @($VCMD, @(@{ type = 'text'; text = $FAILL })))))).Code -eq 2)
    Check 'close-task.ps1 GATE SKIP after a FAIL allows' ((Go (Payload $repo (TrMix 'tr\ct.jsonl' @(@($VCMD, $FAILL), @('powershell -NoProfile -File scripts/close-task.ps1 -SkipIfGated', 'GATE SKIP: tree abc already gated'))))).Code -eq 0)
    Check 'verify.ps1 after cd && with a pipe tail counts' ((Go (Payload $repo (TrMix 'tr\cd.jsonl' @(@($VCMD, $FAILL), @('cd wt && powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore | Select-Object -Last 40', 'TEST PASS fast'))))).Code -eq 0)

    # --- 3c. HOOK1-fix2: only a single verify.ps1/close-task.ps1 Bash/PowerShell call with a tool_use present in the tail counts
    Check 'Grep result (no command) quoting TEST PASS after a real FAIL still blocks' ((Go (Payload $repo (TrMix 'tr\f2-grep.jsonl' @(@($VCMD, $FAILL), @('TEST PASS', "TEST PASS fast (30s)", 'Grep'))))).Code -eq 2)
    Check 'Read/Task result (no command) with a pass marker after a FAIL still blocks' ((Go (Payload $repo (TrMix 'tr\f2-read.jsonl' @(@($VCMD, $FAILL), @('x.log', "TEST PASS", 'Read'), @('t', "TEST PASS", 'Task'), @('mcp', "GATE SKIP: tree x", 'mcp__x__y'))))).Code -eq 2)
    Check 'orphan result (tool_use not in the tail) with a pass marker after a FAIL still blocks' ((Go (Payload $repo (Tr 'tr\f2-orph.jsonl' @($FAILL) "`n" $false $utf8.GetBytes((Pair 'ghost' $VCMD 'TEST PASS')[1] + "`n")))).Code -eq 2)
    Check 'orphan result alone does not count as a pass (code changed, never verified blocks)' ((Go (Payload $repo (Tr 'tr\f2-orph2.jsonl' @() "`n" $false $utf8.GetBytes((Pair 'ghost' $VCMD 'TEST PASS')[1] + "`n")))).Code -eq 2)
    Check 'orphan result with a FAIL marker does not block a real PASS' ((Go (Payload $repo (Tr 'tr\f2-orph3.jsonl' @($PASSL) "`n" $false $utf8.GetBytes((Pair 'ghost' $VCMD $FAILL)[1] + "`n")))).Code -eq 0)
    Check 'verify.ps1 ; cat old.log: the cat output is not counted' ((Go (Payload $repo (TrMix 'tr\f2-semi.jsonl' @(@($VCMD, $FAILL), @("$VCMD ; cat old.log", "TEST PASS fast (30s)"))))).Code -eq 2)
    Check 'verify.ps1 && cat old.log with a FAIL then PASS in one result is not counted at all' ((Go (Payload $repo (TrMix 'tr\f2-and.jsonl' @(@($VCMD, $FAILL), @("$VCMD && cat old.log", 'TEST PASS'))))).Code -eq 2)
    Check 'verify.ps1 || echo / newline chain is not counted' ((Go (Payload $repo (TrMix 'tr\f2-or.jsonl' @(@($VCMD, $FAILL), @("$VCMD || echo x", 'TEST PASS'), @("$VCMD`ncat old.log", 'TEST PASS'))))).Code -eq 2)
    Check 'verify.ps1 piped to cat old.log style tail (not Select-Object/tail/head) is not counted' ((Go (Payload $repo (TrMix 'tr\f2-pipe.jsonl' @(@($VCMD, $FAILL), @("$VCMD | Tee-Object x.log", 'TEST PASS'))))).Code -eq 2)
    Check 'verify.ps1 | Select-Object -Last 40 2>&1 still counts' ((Go (Payload $repo (TrMix 'tr\f2-sel.jsonl' @(@($VCMD, $FAILL), @("$VCMD 2>&1 | Select-Object -Last 40", 'TEST PASS'), @($VCMD, 'ok'))))).Code -eq 0)
    Check 'verify.ps1 | tail -n 5 old.log does not count' ((Go (Payload $repo (TrMix 'tr\f2-0.jsonl' @(@($VCMD, $FAILL), @("$VCMD | tail -n 5 old.log", 'TEST PASS'), @($VCMD, 'ok'))))).Code -eq 2)
    Check 'verify.ps1 | head -n 5 old.log does not count' ((Go (Payload $repo (TrMix 'tr\f2-1.jsonl' @(@($VCMD, $FAILL), @("$VCMD | head -n 5 old.log", 'TEST PASS'), @($VCMD, 'ok'))))).Code -eq 2)
    Check 'verify.ps1 | Select-Object -InputObject (Get-Content old.log) does not count' ((Go (Payload $repo (TrMix 'tr\f2-2.jsonl' @(@($VCMD, $FAILL), @("$VCMD | Select-Object -InputObject (Get-Content old.log)", 'TEST PASS'), @($VCMD, 'ok'))))).Code -eq 2)
    Check 'PowerShell tool verify call counts' ((Go (Payload $repo (TrMix 'tr\f2-ps.jsonl' @(@($VCMD, $FAILL), @($VCMD, 'TEST PASS', 'PowerShell'))))).Code -eq 0)
    Check 'result of a non-Bash tool whose input happens to be verify.ps1 does not count' ((Go (Payload $repo (TrMix 'tr\f2-task.jsonl' @(@($VCMD, $FAILL), @($VCMD, 'TEST PASS', 'Task'))))).Code -eq 2)

    # --- 4. non-ASCII path, BOM, CRLF
    $tAcc = Tr "tr\dir $accent\t $accent.jsonl" @($PASSL, $FAILL)
    Check 'non-ASCII transcript path: PASS then FAIL blocks' ((Go (Payload $repo $tAcc)).Code -eq 2)
    $tAcc2 = Tr "tr\dir $accent\u $accent.jsonl" @($FAILL, $PASSL)
    Check 'non-ASCII transcript path: FAIL then PASS allows' ((Go (Payload $repo $tAcc2)).Code -eq 0)
    Check 'non-ASCII cwd with non-ASCII branch name blocks' ((Go (Payload $repoEvil $tFail)).Code -eq 2)
    Check 'transcript with BOM: PASS then FAIL blocks' ((Go (Payload $repo (Tr 'tr\bom1.jsonl' @($PASSL, $FAILL) "`n" $true))).Code -eq 2)
    Check 'transcript with BOM: FAIL then PASS allows' ((Go (Payload $repo (Tr 'tr\bom2.jsonl' @($FAILL, $PASSL) "`n" $true))).Code -eq 0)
    Check 'transcript with CRLF: PASS then FAIL blocks' ((Go (Payload $repo (Tr 'tr\crlf1.jsonl' @($PASSL, $FAILL) "`r`n"))).Code -eq 2)
    Check 'transcript with CRLF: FAIL then PASS allows' ((Go (Payload $repo (Tr 'tr\crlf2.jsonl' @($FAILL, $PASSL) "`r`n"))).Code -eq 0)
    $bomPayload = [string][char]0xFEFF + "`r`n" + (Payload $repo $tFail) + "`r`n"
    Check 'stdin payload with BOM and CRLF is still parsed (blocks)' ((Go $bomPayload).Code -eq 2)
    $nonAsciiPayload = Payload $repo (Tr "tr\payload $accent.jsonl" @($PASSL, $FAILL))
    Check 'stdin bytes are decoded as UTF-8 (non-ASCII paths in the payload)' ((Go $nonAsciiPayload).Code -eq 2)

    # --- arguments
    Check 'usage: unknown argument -> exit 2' ((Run (Payload $repo $tFail) '--bogus').Code -eq 2)
    Check 'usage: -Base with shell metacharacters -> exit 2' ((Run (Payload $repo $tFail) "-Base `"main;calc`" -LogFile `"$log`"").Code -eq 2)
    Check 'usage: -Base starting with a dash -> exit 2' ((Run (Payload $repo $tFail) "-Base `"-x`" -LogFile `"$log`"").Code -eq 2)

    # --- log: one TSV line per decision, never transcript text, injection-safe, never changes the verdict
    $canary = 'CANARY-SELFTEST-1234'
    $null = Go (Payload $repo (Tr 'tr\secret.jsonl' @($canary, $PASSL, $FAILL)))
    $null = Go (Payload $repoEvil $tFail)
    $txt = if (Test-Path -LiteralPath $log) { [IO.File]::ReadAllText($log, $utf8) } else { "" }
    Check 'log: has ALLOW and BLOCK lines' ($txt -match "`tALLOW`t" -and $txt -match "`tBLOCK`t")
    Check 'log: never contains transcript text' (-not $txt.Contains($canary))
    $counts = @($txt -split "`r?`n" | Where-Object { $_ } | ForEach-Object { ($_ -split "`t").Count })
    Check 'log: every line has the same 4 fields' (($counts | Where-Object { $_ -ne 4 }).Count -eq 0) ($counts -join ',')
    Check 'log: branch name is sanitized' ($txt -notmatch [regex]::Escape([string][char]0x2615))
    $dirAsLog = Join-Path $tmp 'a-dir'; New-Item -ItemType Directory -Force -Path $dirAsLog | Out-Null
    Check 'unwritable log does not change the verdict (block)' ((Run (Payload $repo $tFail) "-LogFile `"$dirAsLog`"").Code -eq 2)
    Check 'unwritable log does not change the verdict (allow)' ((Run (Payload $repo $tFailPass) "-LogFile `"$dirAsLog`"").Code -eq 0)
    $rot = Join-Path $tmp 'rot.log'; [IO.File]::WriteAllText($rot, ('x' * 300000), $utf8)
    $null = Run (Payload $repo $tFailPass) "-LogFile `"$rot`""
    Check 'log: oversize log rotated to .1' ((Test-Path -LiteralPath ($rot + '.1')) -and (Get-Item -LiteralPath $rot).Length -lt 1000)

    # --- 5. production default invocation: no optional arguments; the default log lands under a throwaway USERPROFILE
    $profileDir = Join-Path $tmp 'profile'
    New-Item -ItemType Directory -Force -Path $profileDir | Out-Null
    $env1 = @{ USERPROFILE = $profileDir; RYZHUK_STOPGATE_LOG = '' }
    $pd = Run (Payload $repo $tPassFail) '' $env1
    Check 'default invocation: PASS then FAIL blocks' ($pd.Code -eq 2) "exit=$($pd.Code) $($pd.Text)"
    $pa = Run (Payload $repo $tFailPass) '' $env1
    Check 'default invocation: FAIL then PASS allows' ($pa.Code -eq 0) "exit=$($pa.Code) $($pa.Text)"
    $defLog = Join-Path $profileDir '.claude\tools\sessions\stop-gate.log'
    Check 'default invocation: default log path used (under the throwaway profile)' ((Test-Path -LiteralPath $defLog) -and ([IO.File]::ReadAllText($defLog, $utf8) -match "`tBLOCK`tlast-verify-failed`t"))
    $envLog = Join-Path $tmp 'env.log'
    $null = Run (Payload $repo $tFail) '' @{ RYZHUK_STOPGATE_LOG = $envLog }
    Check 'default invocation: env log override used' (Test-Path -LiteralPath $envLog)

    # --- wiring in .claude/settings.json (checked in)
    $repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $cfgText = [IO.File]::ReadAllText((Join-Path $repoRoot '.claude\settings.json'), $utf8)
    $cfg = $null
    try { $cfg = $cfgText | ConvertFrom-Json } catch { }
    Check 'settings-valid: settings.json parses as JSON' ($null -ne $cfg)
    $stops = @($cfg.hooks.Stop | ForEach-Object { $_.hooks })
    $one = @($stops | Where-Object { $_.command -match 'CLAUDE_PROJECT_DIR.*stop-gate\.ps1' })
    Check 'settings-valid: Stop hook runs stop-gate.ps1 via CLAUDE_PROJECT_DIR with a timeout' ($one.Count -eq 1 -and $one[0].type -eq 'command' -and [int]$one[0].timeout -gt 0) (($stops | ForEach-Object { $_.command }) -join ' | ')
    Check 'settings-valid: the other hook events are still wired' (@($cfg.hooks.PreToolUse).Count -ge 3 -and @($cfg.hooks.SubagentStop).Count -ge 1 -and @($cfg.hooks.PostToolUse).Count -ge 1 -and @($cfg.hooks.SessionStart).Count -ge 1)
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad -gt 0) { Write-Output "SELFTEST FAIL ($($script:bad))"; exit 1 }
Write-Output 'ALL PASS'
exit 0
