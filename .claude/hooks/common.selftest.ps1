# Self-test for lib/common.ps1 (process v2 stage 7b). Prints PASS/FAIL, exit 1 on any FAIL.
$lib = Join-Path $PSScriptRoot 'lib/common.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-common-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
# Runs a snippet in a child powershell with the library dot-sourced; stdin = raw bytes. The snippet goes through a temp .ps1.
function Child([string]$snippet, [byte[]]$stdin = @()) {
    $f = Join-Path $tmp ('c{0}.ps1' -f [Guid]::NewGuid().ToString('N').Substring(0, 6))
    [IO.File]::WriteAllText($f, (". '$lib'`n" + $snippet), (New-Object System.Text.UTF8Encoding($true)))
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$f`""
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $p = [System.Diagnostics.Process]::Start($psi)
    if ($stdin.Length) { $p.StandardInput.BaseStream.Write($stdin, 0, $stdin.Length) }
    $p.StandardInput.Close()
    $o = $p.StandardOutput.ReadToEnd(); $null = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Text = $o.Trim() }
}
$u8 = New-Object System.Text.UTF8Encoding($false)
try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Check 'lib exists' (Test-Path -LiteralPath $lib)
    $r = Child '$p = Read-HookPayload; [Console]::OutputEncoding = [Text.Encoding]::UTF8; $p.a' ($u8.GetBytes('{"a":"caff' + [char]0xE8 + '"}'))
    Check 'Read-HookPayload parses UTF-8 JSON' ($r.Text -eq ('caff' + [char]0xE8)) $r.Text
    $r = Child '$p = Read-HookPayload; $p.a' (@(0xEF, 0xBB, 0xBF) + $u8.GetBytes('{"a":"bom"}'))
    Check 'Read-HookPayload strips a BOM' ($r.Text -eq 'bom') $r.Text
    $r = Child '$p = Read-HookPayload; if ($null -eq $p) { "NULL" } else { "OBJ" }' ($u8.GetBytes('not json {'))
    Check 'Read-HookPayload returns null for unreadable input' ($r.Text -eq 'NULL') $r.Text
    $r = Child '$p = Read-HookPayload; if ($null -eq $p) { "NULL" } else { "OBJ" }' @()
    Check 'Read-HookPayload returns null for empty stdin' ($r.Text -eq 'NULL') $r.Text
    $r = Child '$null = Read-HookPayload; $script:HookRaw' ($u8.GetBytes('raw text {'))
    Check 'raw text stays available after a failed parse' ($r.Text -eq 'raw text {') $r.Text
    $r = Child 'Test-LoopGuard ([pscustomobject]@{ stop_hook_active = $true })'
    Check 'Test-LoopGuard true for stop_hook_active' ($r.Text -eq 'True') $r.Text
    $r = Child 'Test-LoopGuard ([pscustomobject]@{ stop_hook_active = "TRUE" })'
    Check 'Test-LoopGuard true for string TRUE' ($r.Text -eq 'True') $r.Text
    $r = Child 'Test-LoopGuard ([pscustomobject]@{ stop_hook_active = $false })'
    Check 'Test-LoopGuard false otherwise' ($r.Text -eq 'False') $r.Text
    $r = Child 'Test-LoopGuard $null'
    Check 'Test-LoopGuard false for null payload' ($r.Text -eq 'False') $r.Text
    $r = Child '[int](Get-ReadCap)'
    Check 'Get-ReadCap is 24 KB' ($r.Text -eq '24576') $r.Text
    $log = Join-Path $tmp 'sub/x.log'
    $null = Child ("Write-HookLog -File '{0}' -Fields @('a', ""b`tc`r`nd"", 3)" -f $log)
    $txt = if (Test-Path -LiteralPath $log) { [IO.File]::ReadAllText($log) } else { '' }
    Check 'Write-HookLog writes ONE tab-separated line, control chars flattened' ((@($txt -split "\r?\n" | Where-Object { $_ }).Count -eq 1) -and (($txt.TrimEnd() -split "`t").Count -eq 4)) $txt
    [IO.File]::WriteAllText($log, ('x' * 300000), $u8)
    $null = Child ("Write-HookLog -File '{0}' -Fields @('z')" -f $log)
    Check 'Write-HookLog rotates above 256 KB' ((Test-Path "$log.1") -and (Get-Item $log).Length -lt 1000)
    $r = Child ("Write-HookLog -File '{0}' -Fields @('z')" -f (Join-Path $tmp 'a\<>?*\bad.log'))
    Check 'Write-HookLog never throws on a bad path' ($r.Code -eq 0) "exit=$($r.Code)"
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:bad) { Write-Output "SELFTEST FAIL ($script:bad)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
