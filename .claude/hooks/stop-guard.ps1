# Stop hook (TOKEN1): do not let a session end while the last build/test verdict recorded by filter-output.ps1 is RED.
# Payload on stdin (JSON): session_id. State: <state>/<session>.json (verdict, sig, count, blocks); dir: see hook-state.ps1.
# RED and fewer than 2 blocks so far -> block (exit 2, reason on stderr), blocks counted in the state file (cap of 2 per session,
# also when stop_hook_active is true: the cap, not that flag, ends the loop). RED with the same normalised error twice in a row ->
# allow the stop and write ONE report line on stderr (retrying does not help). GREEN, unknown, no state, bad input -> allow.
# Not a security gate: it only ever delays a stop, so every error fails open (exit 0). The messages avoid the marker words that
# stop-gate.ps1 matches in the transcript.
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$Cap = 2
try {
    $stdin = [Console]::OpenStandardInput()
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 65536
    while (($n = $stdin.Read($buf, 0, $buf.Length)) -gt 0) { $ms.Write($buf, 0, $n); if ($ms.Length -gt 1MB) { exit 0 } }
    $raw = $utf8.GetString($ms.ToArray()).TrimStart([char]0xFEFF)
    if (-not $raw.Trim()) { exit 0 }
    $p = $raw | ConvertFrom-Json
    if ($p -isnot [pscustomobject]) { exit 0 }
    . (Join-Path $PSScriptRoot 'hook-state.ps1')
    $dir = Get-StateDir
    if (-not $dir) { exit 0 }
    $key = Get-SessionKey $p.session_id
    $file = Join-Path $dir ($key + '.json')
    if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or -not (Test-WritableState $file)) { exit 0 }
    $st = [IO.File]::ReadAllText($file, $utf8) | ConvertFrom-Json
    if ($st -isnot [pscustomobject] -or $st.verdict -ne 'RED') { exit 0 }
    $count = if ($null -ne $st.count) { [int]$st.count } else { 0 }
    $blocks = if ($null -ne $st.blocks) { [int]$st.blocks } else { 0 }
    if ($count -ge 2) {
        [Console]::Error.WriteLine("stop-guard: same error twice ($($st.sig)); stopping, report it instead of retrying.")
        exit 0
    }
    if ($blocks -ge $Cap) { exit 0 }
    $st.blocks = $blocks + 1
    [IO.File]::WriteAllText($file, ($st | ConvertTo-Json -Compress), $utf8)
    [Console]::Error.WriteLine("Blocked ($($blocks + 1)/$Cap): the last build or test run in this session ended red. Fix the cause and rerun scripts/verify.ps1, or state in the report that the task is NOT done and why.")
    exit 2
}
catch { exit 0 }
